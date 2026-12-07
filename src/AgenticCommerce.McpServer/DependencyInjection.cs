using AgenticCommerce.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace AgenticCommerce.McpServer;

public static class DependencyInjection
{
    public static IServiceCollection AddAgenticCommerceMcpServer(this IServiceCollection services)
    {
        services.AddScoped<CatalogMcpTools>();
        services.AddScoped<IMcpToolProvider, McpToolCatalogService>();

        services
            .AddMcpServer(options =>
            {
                options.ServerInfo = new()
                {
                    Name = "OperacoesVarejoAtlas.McpServer",
                    Version = "1.0.0"
                };
            })
            .WithHttpTransport()
            .WithTools<CatalogMcpTools>();

        return services;
    }
}
