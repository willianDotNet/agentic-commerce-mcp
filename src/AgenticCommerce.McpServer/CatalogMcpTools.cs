using System.ComponentModel;
using System.Text.Json;
using AgenticCommerce.Application.Abstractions;
using AgenticCommerce.Application.CQRS;
using AgenticCommerce.Application.Proposals;
using AgenticCommerce.Domain;
using ModelContextProtocol.Server;

namespace AgenticCommerce.McpServer;

/// <summary>
/// Official Model Context Protocol (MCP) tool definitions for Operações Varejo Atlas.
/// Read tools dispatch CQRS read queries directly; write-intent tools ONLY create PendingApproval proposals.
/// </summary>
[McpServerToolType]
public sealed class CatalogMcpTools(
    IActorContextAccessor actorAccessor,
    FindIncompleteProductsHandler incompleteHandler,
    GetCategorySummaryHandler categoryHandler,
    SearchCatalogHandler searchHandler,
    ProposalWorkflowService proposalService)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [McpServerTool(
        Name = "find_incomplete_products",
        Title = "Encontrar produtos com cadastro incompleto",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true)]
    [Description("Lista produtos ativos da organização atual que possuem campos obrigatórios ausentes (descrição, preço, marca ou imagem).")]
    public async Task<string> FindIncompleteProductsAsync(
        [Description("Categoria opcional para filtrar os produtos incompletos (ex: Eletronicos, Escritorio).")]
        string? category = null,
        CancellationToken cancellationToken = default)
    {
        var orgId = actorAccessor.Current.OrganizationId;
        var results = await incompleteHandler.HandleAsync(
            new FindIncompleteProductsQuery(orgId, category),
            cancellationToken);
        return JsonSerializer.Serialize(results, JsonOptions);
    }

    [McpServerTool(
        Name = "get_category_pricing",
        Title = "Consultar resumo de preços e estoque por categoria",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true)]
    [Description("Retorna estatísticas de quantidade, itens incompletos, estoque total e preços (mínimo, máximo e médio) por categoria da organização atual.")]
    public async Task<string> GetCategoryPricingAsync(
        [Description("Categoria opcional para resumir (ex: Eletronicos, Casa, Escritorio).")]
        string? category = null,
        CancellationToken cancellationToken = default)
    {
        var orgId = actorAccessor.Current.OrganizationId;
        var results = await categoryHandler.HandleAsync(
            new GetCategorySummaryQuery(orgId, category),
            cancellationToken);
        return JsonSerializer.Serialize(results, JsonOptions);
    }

    [McpServerTool(
        Name = "search_catalog",
        Title = "Pesquisar catálogo da organização",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true)]
    [Description("Busca produtos ativos por SKU, nome ou descrição no catálogo isolado da organização atual.")]
    public async Task<string> SearchCatalogAsync(
        [Description("Termo de busca (SKU, nome ou trecho da descrição).")]
        string? searchTerm = null,
        [Description("Categoria opcional para filtrar.")]
        string? category = null,
        CancellationToken cancellationToken = default)
    {
        var orgId = actorAccessor.Current.OrganizationId;
        var results = await searchHandler.HandleAsync(
            new SearchCatalogQuery(orgId, searchTerm, category),
            cancellationToken);
        return JsonSerializer.Serialize(results, JsonOptions);
    }

    [McpServerTool(
        Name = "propose_price_adjustment",
        Title = "Propor ajuste de preço (requer aprovação humana)",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false)]
    [Description("Cria uma proposta de alteração de preço (PendingApproval) para revisão humana. Nunca altera o catálogo diretamente.")]
    public async Task<string> ProposePriceAdjustmentAsync(
        [Description("SKU do produto alvo (ex: ATL-KEY-001).")]
        string sku,
        [Description("Novo preço sugerido em reais (ex: 359.90).")]
        decimal proposedPrice,
        [Description("Justificativa comercial da alteração de preço.")]
        string reason,
        CancellationToken cancellationToken = default)
    {
        var proposal = await proposalService.CreatePriceAdjustmentProposalAsync(
            sku, proposedPrice, reason, agentRunId: null, cancellationToken);
        return JsonSerializer.Serialize(proposal, JsonOptions);
    }

    [McpServerTool(
        Name = "propose_description_update",
        Title = "Propor atualização de descrição (requer aprovação humana)",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false)]
    [Description("Cria uma proposta de atualização de descrição (PendingApproval) para um SKU existente. Nunca altera o catálogo diretamente.")]
    public async Task<string> ProposeDescriptionUpdateAsync(
        [Description("SKU do produto alvo.")]
        string sku,
        [Description("Texto completo da nova descrição sugerida.")]
        string proposedDescription,
        [Description("Motivo da atualização da descrição.")]
        string reason,
        CancellationToken cancellationToken = default)
    {
        var proposal = await proposalService.CreateDescriptionUpdateProposalAsync(
            sku, proposedDescription, reason, agentRunId: null, cancellationToken);
        return JsonSerializer.Serialize(proposal, JsonOptions);
    }

    [McpServerTool(
        Name = "propose_new_product",
        Title = "Propor cadastro de novo produto (requer aprovação humana)",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false)]
    [Description("Cria uma proposta de cadastro de novo produto (PendingApproval) para revisão por CatalogManager. Nunca insere diretamente no catálogo.")]
    public async Task<string> ProposeNewProductAsync(
        [Description("Código SKU único (ex: ATL-LUM-099).")]
        string sku,
        [Description("Nome comercial do produto.")]
        string name,
        [Description("Categoria do produto.")]
        string category,
        [Description("Preço sugerido.")]
        decimal price,
        [Description("Quantidade inicial de estoque.")]
        int stockQuantity = 10,
        [Description("Descrição detalhada opcional.")]
        string? description = null,
        [Description("Marca do produto.")]
        string? brand = null,
        [Description("Justificativa de negócio.")]
        string reason = "Sugestão de novo item via agente MCP",
        CancellationToken cancellationToken = default)
    {
        var payload = new CreateProductPayload(sku, name, category, description, price, stockQuantity, brand, ImageUrl: null);
        var proposal = await proposalService.CreateNewProductProposalAsync(
            payload, reason, agentRunId: null, cancellationToken);
        return JsonSerializer.Serialize(proposal, JsonOptions);
    }
}
