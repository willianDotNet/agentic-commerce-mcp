using System.Text.Json;
using System.Text.Json.Serialization;
using AgenticCommerce.Api.Security;
using AgenticCommerce.Application;
using AgenticCommerce.Application.Abstractions;
using AgenticCommerce.Application.AI;
using AgenticCommerce.Application.CQRS;
using AgenticCommerce.Application.Proposals;
using AgenticCommerce.Domain;
using AgenticCommerce.Infrastructure;
using AgenticCommerce.Infrastructure.Persistence;
using AgenticCommerce.Infrastructure.Security;
using AgenticCommerce.McpServer;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IActorContextAccessor, HttpActorContextAccessor>();

builder.Services.AddCommerceApplication();
builder.Services.AddAgenticCommerceMcpServer();
builder.Services.AddCommerceInfrastructure(builder.Configuration);

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyOrigin()
              .AllowAnyHeader()
              .AllowAnyMethod());
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
    await CatalogDataSeeder.SeedAsync(db);
}

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

// Global domain exception mapping
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (ForbiddenAccessException ex)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new { error = ex.Message, code = "FORBIDDEN" });
    }
    catch (NotFoundException ex)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        await context.Response.WriteAsJsonAsync(new { error = ex.Message, code = "NOT_FOUND" });
    }
    catch (GovernanceBlockedException ex)
    {
        context.Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
        await context.Response.WriteAsJsonAsync(new { error = ex.Message, code = ex.Code });
    }
    catch (BusinessRuleException ex)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new { error = ex.Message, code = "BUSINESS_RULE_VIOLATION" });
    }
});

var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    Converters = { new JsonStringEnumConverter() }
};

app.MapGet("/health", () => Results.Ok(new
{
    status = "Healthy",
    service = "AgenticCommerce.Api",
    store = "Operações Varejo Atlas",
    timestampUtc = DateTimeOffset.UtcNow
})).AllowAnonymous();

// Dev persona JWT issuer (simulates IdP/Keycloak tokens for local showcase)
app.MapGet("/api/auth/personas", () => Results.Ok(JwtTokenService.BuiltInPersonas))
   .AllowAnonymous();

app.MapPost("/api/auth/dev-token", (DevTokenRequest request, JwtTokenService tokenService) =>
{
    var (token, persona) = tokenService.IssueTokenForPersona(request.PersonaId);
    return Results.Ok(new { accessToken = token, persona });
}).AllowAnonymous();

app.MapGet("/api/auth/me", (IActorContextAccessor actorAccessor) => Results.Ok(actorAccessor.Current))
   .RequireAuthorization();

// Official Model Context Protocol HTTP endpoint
app.MapMcp("/mcp");

// MCP tool catalog discovery & AI provider status
app.MapGet("/api/mcp/tools", (IMcpToolProvider toolProvider) => Results.Ok(toolProvider.GetToolDescriptors()))
   .RequireAuthorization();

app.MapGet("/api/agent/providers", (IChatClientProviderFactory factory) => Results.Ok(factory.GetProviderCapabilities()))
   .RequireAuthorization();

// SSE Streaming endpoints (POST for structured payload, GET for native EventSource)
app.MapPost("/api/agent/run-stream", async (
    AgentRunRequest request,
    CommerceAgentOrchestrator orchestrator,
    HttpContext httpContext,
    CancellationToken ct) =>
{
    await WriteSseStreamAsync(httpContext, orchestrator.RunStreamAsync(request, ct), jsonOptions, ct);
}).RequireAuthorization();

app.MapGet("/api/agent/stream", async (
    string prompt,
    string? provider,
    int? maxToolCalls,
    CommerceAgentOrchestrator orchestrator,
    HttpContext httpContext,
    CancellationToken ct) =>
{
    var request = new AgentRunRequest(prompt, provider ?? AgentProviderNames.LocalDeterministic, maxToolCalls);
    await WriteSseStreamAsync(httpContext, orchestrator.RunStreamAsync(request, ct), jsonOptions, ct);
}).RequireAuthorization();

// Catalog read queries (org-isolated via JWT organization_id)
app.MapGet("/api/catalog", async (
    string? search,
    string? category,
    IActorContextAccessor actorAccessor,
    SearchCatalogHandler handler,
    CancellationToken ct) =>
{
    var results = await handler.HandleAsync(new SearchCatalogQuery(actorAccessor.Current.OrganizationId, search, category), ct);
    return Results.Ok(results);
}).RequireAuthorization();

app.MapGet("/api/catalog/incomplete", async (
    string? category,
    IActorContextAccessor actorAccessor,
    FindIncompleteProductsHandler handler,
    CancellationToken ct) =>
{
    var results = await handler.HandleAsync(new FindIncompleteProductsQuery(actorAccessor.Current.OrganizationId, category), ct);
    return Results.Ok(results);
}).RequireAuthorization();

app.MapGet("/api/catalog/categories", async (
    string? category,
    IActorContextAccessor actorAccessor,
    GetCategorySummaryHandler handler,
    CancellationToken ct) =>
{
    var results = await handler.HandleAsync(new GetCategorySummaryQuery(actorAccessor.Current.OrganizationId, category), ct);
    return Results.Ok(results);
}).RequireAuthorization();

// Proposal approval workflow (human-in-the-loop + server-side RBAC/org authorization)
app.MapGet("/api/proposals", async (
    ProposalStatus? status,
    IActorContextAccessor actorAccessor,
    ICommerceStore store,
    CancellationToken ct) =>
{
    var proposals = await store.GetProposalsAsync(actorAccessor.Current.OrganizationId, status, ct);
    return Results.Ok(proposals);
}).RequireAuthorization();

app.MapPost("/api/proposals/{id:guid}/approve", async (
    Guid id,
    ProposalDecisionNotes? body,
    ProposalWorkflowService workflowService,
    CancellationToken ct) =>
{
    var result = await workflowService.ApproveProposalAsync(id, body?.Notes, ct);
    return Results.Ok(result);
}).RequireAuthorization();

app.MapPost("/api/proposals/{id:guid}/reject", async (
    Guid id,
    ProposalDecisionNotes? body,
    ProposalWorkflowService workflowService,
    CancellationToken ct) =>
{
    var proposal = await workflowService.RejectProposalAsync(id, body?.Notes, ct);
    return Results.Ok(proposal);
}).RequireAuthorization();

// Direct execution vs Approved-flow guardrail comparison & Governance policy
app.MapPost("/api/governance/compare", async (
    CompareGovernanceRequest request,
    ProposalWorkflowService workflowService,
    CancellationToken ct) =>
{
    var comparison = await workflowService.CompareDirectVsApprovedAsync(request, ct);
    return Results.Ok(comparison);
}).RequireAuthorization();

app.MapGet("/api/governance/policy", async (
    IActorContextAccessor actorAccessor,
    ICommerceStore store,
    CancellationToken ct) =>
{
    var policy = await store.GetPolicyAsync(actorAccessor.Current.OrganizationId, ct);
    return Results.Ok(policy);
}).RequireAuthorization();

app.MapGet("/api/audit", async (
    int? limit,
    IActorContextAccessor actorAccessor,
    ICommerceStore store,
    CancellationToken ct) =>
{
    var entries = await store.GetAuditEntriesAsync(actorAccessor.Current.OrganizationId, limit ?? 100, ct);
    return Results.Ok(entries);
}).RequireAuthorization();

app.Run();

static async Task WriteSseStreamAsync(
    HttpContext httpContext,
    IAsyncEnumerable<AgentStreamEvent> events,
    JsonSerializerOptions jsonOptions,
    CancellationToken ct)
{
    httpContext.Response.StatusCode = StatusCodes.Status200OK;
    httpContext.Response.ContentType = "text/event-stream; charset=utf-8";
    httpContext.Response.Headers.CacheControl = "no-cache, no-store";
    httpContext.Response.Headers["X-Accel-Buffering"] = "no";

    await foreach (var evt in events.WithCancellation(ct))
    {
        var payload = JsonSerializer.Serialize(evt, jsonOptions);
        await httpContext.Response.WriteAsync($"event: {evt.EventType}\n", ct);
        await httpContext.Response.WriteAsync($"data: {payload}\n\n", ct);
        await httpContext.Response.Body.FlushAsync(ct);
    }
}

public sealed record DevTokenRequest(string PersonaId);
public sealed record ProposalDecisionNotes(string? Notes = null);

public partial class Program;
