using System.Text;
using AgenticCommerce.Application.Abstractions;
using AgenticCommerce.Infrastructure.Persistence;
using AgenticCommerce.Infrastructure.Security;
using AgenticCommerce.Infrastructure.Telemetry;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace AgenticCommerce.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddCommerceInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var dbProvider = configuration["Database:Provider"];
        var postgresConnection = configuration.GetConnectionString("Postgres");
        var usePostgres = string.Equals(dbProvider, "PostgreSQL", StringComparison.OrdinalIgnoreCase) &&
                          !string.IsNullOrWhiteSpace(postgresConnection);

        if (usePostgres)
        {
            services.AddDbContext<CommerceDbContext>(options => options.UseNpgsql(postgresConnection));
        }
        else
        {
            var inMemoryName = configuration["Database:InMemoryName"] ?? "AgenticCommerceAtlasDb";
            services.AddDbContext<CommerceDbContext>(options => options.UseInMemoryDatabase(inMemoryName));
        }

        services.AddScoped<ICommerceStore, EfCommerceStore>();
        services.AddSingleton<ICommerceTelemetry, CommerceTelemetry>();
        services.AddSingleton<JwtTokenService>();

        var signingKey = configuration["Jwt:SigningKey"] ?? Environment.GetEnvironmentVariable("JWT_SIGNING_KEY") ?? JwtTokenService.DefaultSigningKey;
        var issuer = configuration["Jwt:Issuer"] ?? "agentic-commerce-mcp";
        var audience = configuration["Jwt:Audience"] ?? "agentic-commerce-console";

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = issuer,
                    ValidateAudience = true,
                    ValidAudience = audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromMinutes(1)
                };

                // Allow EventSource SSE GET requests to authenticate via ?access_token=
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        var accessToken = context.Request.Query["access_token"];
                        if (!string.IsNullOrEmpty(accessToken) &&
                            context.HttpContext.Request.Path.StartsWithSegments("/api/agent/stream"))
                        {
                            context.Token = accessToken;
                        }
                        return Task.CompletedTask;
                    }
                };
            });

        services.AddAuthorization();

        var otel = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(CommerceTelemetry.ServiceName))
            .WithTracing(tracing =>
            {
                tracing
                    .AddSource(CommerceTelemetry.ServiceName)
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation();

                var otlpEndpoint = configuration["OpenTelemetry:OtlpEndpoint"];
                if (!string.IsNullOrWhiteSpace(otlpEndpoint))
                {
                    tracing.AddOtlpExporter(o => o.Endpoint = new Uri(otlpEndpoint));
                }
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddMeter(CommerceTelemetry.ServiceName)
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation();

                var otlpEndpoint = configuration["OpenTelemetry:OtlpEndpoint"];
                if (!string.IsNullOrWhiteSpace(otlpEndpoint))
                {
                    metrics.AddOtlpExporter(o => o.Endpoint = new Uri(otlpEndpoint));
                }
            });

        _ = otel;

        return services;
    }
}
