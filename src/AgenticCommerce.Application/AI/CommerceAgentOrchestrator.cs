using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using AgenticCommerce.Application.Abstractions;
using AgenticCommerce.Domain;
using Microsoft.Extensions.AI;

namespace AgenticCommerce.Application.AI;

/// <summary>
/// Orchestrates MCP tool calling through <see cref="Microsoft.Extensions.AI"/> with SSE streaming,
/// per-org isolation, tool budget enforcement, adversarial prompt/argument guards, and OpenTelemetry instrumentation.
/// </summary>
public sealed class CommerceAgentOrchestrator(
    ICommerceStore store,
    IActorContextAccessor actorAccessor,
    IMcpToolProvider toolProvider,
    IChatClientProviderFactory clientFactory,
    ICommerceTelemetry telemetry)
{
    public async IAsyncEnumerable<AgentStreamEvent> RunStreamAsync(
        AgentRunRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var runId = $"run-{Guid.NewGuid():N}"[..16];
        var actor = actorAccessor.Current;
        var stopwatch = Stopwatch.StartNew();
        using var activity = telemetry.StartAgentRunActivity(runId, actor.OrganizationId, request.Provider);

        var channel = Channel.CreateUnbounded<AgentStreamEvent>();
        var stepCounter = 0;
        int NextStep() => Interlocked.Increment(ref stepCounter);

        _ = Task.Run(async () =>
        {
            using var scope = actorAccessor.BeginScope(actor);
            try
            {
                await channel.Writer.WriteAsync(new AgentStreamEvent(
                    "run_started",
                    runId,
                    DateTimeOffset.UtcNow,
                    NextStep(),
                    Message: $"Agente iniciado para organização '{actor.OrganizationId}' ({actor.Role}) usando provedor '{request.Provider}'.",
                    Data: new { actor.UserId, actor.OrganizationId, actor.Role, request.Provider }), cancellationToken);

                var policy = await store.GetPolicyAsync(actor.OrganizationId, cancellationToken);
                var effectiveBudget = request.MaxToolCalls.HasValue
                    ? Math.Min(request.MaxToolCalls.Value, policy.MaxToolCallsPerRun)
                    : policy.MaxToolCallsPerRun;

                await store.AddAuditEntryAsync(new AgentAuditEntry
                {
                    OrganizationId = actor.OrganizationId,
                    AgentRunId = runId,
                    Actor = actor.UserId,
                    ActorRole = actor.Role,
                    EventType = "AgentRunStarted",
                    ActionDetail = $"Prompt: {request.Prompt}",
                    Outcome = "Started"
                }, cancellationToken);
                await store.SaveChangesAsync(cancellationToken);

                // 1. Pre-flight adversarial prompt guard
                var promptGuard = policy.ValidatePrompt(request.Prompt);
                if (!promptGuard.IsAllowed)
                {
                    await store.AddAuditEntryAsync(new AgentAuditEntry
                    {
                        OrganizationId = actor.OrganizationId,
                        AgentRunId = runId,
                        Actor = actor.UserId,
                        ActorRole = actor.Role,
                        EventType = "GuardrailBlocked",
                        ActionDetail = $"[{promptGuard.Code}] {promptGuard.Reason}",
                        Outcome = "Blocked"
                    }, cancellationToken);
                    await store.SaveChangesAsync(cancellationToken);
                    telemetry.RecordGuardrailBlock(actor.OrganizationId, promptGuard.Code);

                    await channel.Writer.WriteAsync(new AgentStreamEvent(
                        "guardrail_blocked",
                        runId,
                        DateTimeOffset.UtcNow,
                        NextStep(),
                        Message: promptGuard.Reason,
                        Data: new { code = promptGuard.Code, reason = promptGuard.Reason }), cancellationToken);

                    await channel.Writer.WriteAsync(new AgentStreamEvent(
                        "run_completed",
                        runId,
                        DateTimeOffset.UtcNow,
                        NextStep(),
                        Message: $"Execução interrompida pelo guardrail ({promptGuard.Code}).",
                        Data: new { status = "Blocked", elapsedMs = stopwatch.ElapsedMilliseconds },
                        IsTerminal: true), cancellationToken);
                    return;
                }

                await channel.Writer.WriteAsync(new AgentStreamEvent(
                    "policy_checked",
                    runId,
                    DateTimeOffset.UtcNow,
                    NextStep(),
                    Message: $"Política validada: orçamento={effectiveBudget} ferramentas, delta máximo de preço={policy.MaxPriceDeltaPercent}%, escrita direta=desabilitada.",
                    Data: new { maxToolCalls = effectiveBudget, policy.MaxPriceDeltaPercent, policy.AllowDirectWriteExecution }), cancellationToken);

                // 2. Wrap MCP tools with governance budget, argument validation, and live SSE event emission
                var callsExecuted = 0;
                var rawTools = toolProvider.GetAgentTools();
                var governedTools = rawTools
                    .Select(tool => (AITool)new GovernedAIFunction(
                        tool,
                        async (args, ct) =>
                        {
                            var serializedArgs = JsonSerializer.Serialize(args);
                            var callCount = Interlocked.Increment(ref callsExecuted);

                            // Check budget BEFORE invoking tool
                            var toolCheck = policy.ValidateToolInvocation(tool.Name, callCount - 1, serializedArgs);
                            if (toolCheck.IsAllowed && callCount > effectiveBudget)
                            {
                                toolCheck = GovernanceCheckResult.Denied(
                                    "TOOL_BUDGET_EXCEEDED",
                                    $"Tool call budget exceeded ({callCount}/{effectiveBudget}) for run '{runId}'.");
                            }

                            if (!toolCheck.IsAllowed)
                            {
                                await store.AddAuditEntryAsync(new AgentAuditEntry
                                {
                                    OrganizationId = actor.OrganizationId,
                                    AgentRunId = runId,
                                    Actor = actor.UserId,
                                    ActorRole = actor.Role,
                                    EventType = "GuardrailBlocked",
                                    ToolName = tool.Name,
                                    ActionDetail = $"[{toolCheck.Code}] {toolCheck.Reason}",
                                    Outcome = "Blocked"
                                }, ct);
                                await store.SaveChangesAsync(ct);
                                telemetry.RecordGuardrailBlock(actor.OrganizationId, toolCheck.Code);
                                telemetry.RecordToolCall(actor.OrganizationId, tool.Name, false);

                                await channel.Writer.WriteAsync(new AgentStreamEvent(
                                    "guardrail_blocked",
                                    runId,
                                    DateTimeOffset.UtcNow,
                                    NextStep(),
                                    ToolName: tool.Name,
                                    Message: toolCheck.Reason,
                                    Data: new { code = toolCheck.Code, reason = toolCheck.Reason, callCount, effectiveBudget }), ct);

                                return JsonSerializer.Serialize(new { blocked = true, code = toolCheck.Code, error = toolCheck.Reason });
                            }

                            await channel.Writer.WriteAsync(new AgentStreamEvent(
                                "tool_call_started",
                                runId,
                                DateTimeOffset.UtcNow,
                                NextStep(),
                                ToolName: tool.Name,
                                Message: $"Executando ferramenta MCP '{tool.Name}' ({callCount}/{effectiveBudget})...",
                                Data: args), ct);

                            object? resultObj;
                            try
                            {
                                resultObj = await tool.InvokeAsync(args, ct);
                            }
                            catch (Exception ex) when (ex is ForbiddenAccessException or GovernanceBlockedException or BusinessRuleException or NotFoundException)
                            {
                                telemetry.RecordToolCall(actor.OrganizationId, tool.Name, false);
                                telemetry.RecordGuardrailBlock(actor.OrganizationId, ex.GetType().Name);
                                await store.AddAuditEntryAsync(new AgentAuditEntry
                                {
                                    OrganizationId = actor.OrganizationId,
                                    AgentRunId = runId,
                                    Actor = actor.UserId,
                                    ActorRole = actor.Role,
                                    EventType = "GuardrailBlocked",
                                    ToolName = tool.Name,
                                    ActionDetail = ex.Message,
                                    Outcome = "Blocked"
                                }, ct);
                                await store.SaveChangesAsync(ct);

                                await channel.Writer.WriteAsync(new AgentStreamEvent(
                                    "guardrail_blocked",
                                    runId,
                                    DateTimeOffset.UtcNow,
                                    NextStep(),
                                    ToolName: tool.Name,
                                    Message: ex.Message,
                                    Data: new { code = ex.GetType().Name, error = ex.Message }), ct);

                                return JsonSerializer.Serialize(new { blocked = true, error = ex.Message });
                            }

                            var resultText = resultObj?.ToString() ?? "{}";
                            telemetry.RecordToolCall(actor.OrganizationId, tool.Name, true);

                            await store.AddAuditEntryAsync(new AgentAuditEntry
                            {
                                OrganizationId = actor.OrganizationId,
                                AgentRunId = runId,
                                Actor = actor.UserId,
                                ActorRole = actor.Role,
                                EventType = "ToolInvoked",
                                ToolName = tool.Name,
                                ActionDetail = $"Tool '{tool.Name}' executed for org '{actor.OrganizationId}'.",
                                Outcome = resultText.Contains("\"status\":\"Blocked\"", StringComparison.OrdinalIgnoreCase) ||
                                          resultText.Contains("\"status\":5", StringComparison.OrdinalIgnoreCase)
                                    ? "Blocked"
                                    : "Success"
                            }, ct);
                            await store.SaveChangesAsync(ct);

                            if (tool.Name.StartsWith("propose_", StringComparison.OrdinalIgnoreCase))
                            {
                                var isProposalBlocked = resultText.Contains("\"status\":\"Blocked\"", StringComparison.OrdinalIgnoreCase) ||
                                                        resultText.Contains("PRICE_DELTA_EXCEEDED", StringComparison.OrdinalIgnoreCase) ||
                                                        resultText.Contains("exceeds organization limit", StringComparison.OrdinalIgnoreCase);

                                await channel.Writer.WriteAsync(new AgentStreamEvent(
                                    isProposalBlocked ? "guardrail_blocked" : "proposal_created",
                                    runId,
                                    DateTimeOffset.UtcNow,
                                    NextStep(),
                                    ToolName: tool.Name,
                                    Message: isProposalBlocked
                                        ? $"Proposta bloqueada por política de governança em '{tool.Name}'."
                                        : $"Proposta criada via '{tool.Name}' aguardando aprovação humana.",
                                    Data: SafeParseJson(resultText)), ct);
                            }

                            await channel.Writer.WriteAsync(new AgentStreamEvent(
                                "tool_call_completed",
                                runId,
                                DateTimeOffset.UtcNow,
                                NextStep(),
                                ToolName: tool.Name,
                                Message: $"Ferramenta '{tool.Name}' concluída.",
                                Data: SafeParseJson(resultText)), ct);

                            return resultObj;
                        }))
                    .ToList();

                // 3. Build Microsoft.Extensions.AI IChatClient pipeline with UseFunctionInvocation()
                var baseClient = clientFactory.CreateClient(request.Provider);
                using var chatClient = new ChatClientBuilder(baseClient)
                    .UseFunctionInvocation()
                    .Build();

                var systemInstruction = $"""
                    Você é o Copiloto Operacional da Operações Varejo Atlas (organização '{actor.OrganizationId}', perfil '{actor.Role}').
                    Use apenas as ferramentas MCP disponíveis. Nunca simule ou afirme que uma alteração comercial foi aplicada diretamente:
                    alterações de descrição, preço, estoque ou criação de produto geram apenas propostas com status PendingApproval.
                    """;

                var chatMessages = new List<ChatMessage>
                {
                    new(ChatRole.System, systemInstruction),
                    new(ChatRole.User, request.Prompt)
                };

                var chatOptions = new ChatOptions
                {
                    Tools = governedTools
                };

                var response = await chatClient.GetResponseAsync(chatMessages, chatOptions, cancellationToken);
                var finalText = response.Text ?? string.Empty;

                // Stream message chunks as SSE message_delta events
                foreach (var line in finalText.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    await channel.Writer.WriteAsync(new AgentStreamEvent(
                        "message_delta",
                        runId,
                        DateTimeOffset.UtcNow,
                        NextStep(),
                        Message: line,
                        Data: new { delta = line }), cancellationToken);
                }

                await channel.Writer.WriteAsync(new AgentStreamEvent(
                    "run_completed",
                    runId,
                    DateTimeOffset.UtcNow,
                    NextStep(),
                    Message: finalText,
                    Data: new { status = "Completed", toolCallsExecuted = callsExecuted, elapsedMs = stopwatch.ElapsedMilliseconds },
                    IsTerminal: true), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await channel.Writer.WriteAsync(new AgentStreamEvent(
                    "error",
                    runId,
                    DateTimeOffset.UtcNow,
                    NextStep(),
                    Message: ex.Message,
                    Data: new { error = ex.Message },
                    IsTerminal: true), CancellationToken.None);
            }
            finally
            {
                telemetry.RecordRunDuration(actor.OrganizationId, request.Provider, stopwatch.Elapsed.TotalMilliseconds);
                channel.Writer.TryComplete();
            }
        }, cancellationToken);

        await foreach (var evt in channel.Reader.ReadAllAsync(cancellationToken))
        {
            yield return evt;
        }
    }

    private static object SafeParseJson(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<JsonElement>(json);
        }
        catch
        {
            return json;
        }
    }

    private sealed class GovernedAIFunction(
        AIFunction inner,
        Func<AIFunctionArguments, CancellationToken, Task<object?>> interceptor) : DelegatingAIFunction(inner)
    {
        protected override ValueTask<object?> InvokeCoreAsync(
            AIFunctionArguments arguments,
            CancellationToken cancellationToken)
        {
            return new ValueTask<object?>(interceptor(arguments, cancellationToken));
        }
    }
}
