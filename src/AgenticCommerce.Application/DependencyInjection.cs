using AgenticCommerce.Application.Abstractions;
using AgenticCommerce.Application.AI;
using AgenticCommerce.Application.CQRS;
using AgenticCommerce.Application.Proposals;
using Microsoft.Extensions.DependencyInjection;

namespace AgenticCommerce.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddCommerceApplication(this IServiceCollection services)
    {
        services.AddHttpClient("Anthropic");
        services.AddHttpClient("Ollama");

        services.AddScoped<FindIncompleteProductsHandler>();
        services.AddScoped<GetCategorySummaryHandler>();
        services.AddScoped<SearchCatalogHandler>();

        services.AddScoped<CreateProductHandler>();
        services.AddScoped<UpdateDescriptionHandler>();
        services.AddScoped<AdjustPriceStockHandler>();

        services.AddScoped<ProposalWorkflowService>();
        services.AddScoped<IChatClientProviderFactory, ChatClientProviderFactory>();
        services.AddScoped<CommerceAgentOrchestrator>();

        return services;
    }
}
