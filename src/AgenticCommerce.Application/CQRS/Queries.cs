using AgenticCommerce.Application.Abstractions;

namespace AgenticCommerce.Application.CQRS;

public sealed record IncompleteProductDto(
    Guid Id,
    string OrganizationId,
    string Sku,
    string Name,
    string Category,
    decimal? Price,
    int StockQuantity,
    IReadOnlyList<string> MissingFields);

public sealed record CategoryPricingSummaryDto(
    string Category,
    int ProductCount,
    int IncompleteCount,
    int TotalStock,
    decimal MinPrice,
    decimal MaxPrice,
    decimal AveragePrice);

public sealed record ProductSummaryDto(
    Guid Id,
    string OrganizationId,
    string Sku,
    string Name,
    string Category,
    string? Description,
    decimal? Price,
    int StockQuantity,
    string? Brand,
    string? ImageUrl,
    bool IsActive,
    bool IsIncomplete,
    IReadOnlyList<string> MissingFields);

public sealed record FindIncompleteProductsQuery(string OrganizationId, string? Category = null);

public sealed record GetCategorySummaryQuery(string OrganizationId, string? Category = null);

public sealed record SearchCatalogQuery(
    string OrganizationId,
    string? SearchTerm = null,
    string? Category = null,
    bool OnlyActive = true);

public sealed class FindIncompleteProductsHandler(ICommerceStore store)
{
    public async Task<IReadOnlyList<IncompleteProductDto>> HandleAsync(
        FindIncompleteProductsQuery query,
        CancellationToken cancellationToken = default)
    {
        var products = await store.GetProductsAsync(query.OrganizationId, cancellationToken);
        return products
            .Where(p => p.IsActive)
            .Where(p => string.IsNullOrWhiteSpace(query.Category) ||
                        string.Equals(p.Category, query.Category, StringComparison.OrdinalIgnoreCase))
            .Where(p => p.IsIncomplete)
            .OrderBy(p => p.Sku, StringComparer.OrdinalIgnoreCase)
            .Select(p => new IncompleteProductDto(
                p.Id,
                p.OrganizationId,
                p.Sku,
                p.Name,
                p.Category,
                p.Price,
                p.StockQuantity,
                p.GetMissingFields()))
            .ToList();
    }
}

public sealed class GetCategorySummaryHandler(ICommerceStore store)
{
    public async Task<IReadOnlyList<CategoryPricingSummaryDto>> HandleAsync(
        GetCategorySummaryQuery query,
        CancellationToken cancellationToken = default)
    {
        var products = await store.GetProductsAsync(query.OrganizationId, cancellationToken);
        var filtered = products
            .Where(p => p.IsActive)
            .Where(p => string.IsNullOrWhiteSpace(query.Category) ||
                        string.Equals(p.Category, query.Category, StringComparison.OrdinalIgnoreCase));

        return filtered
            .GroupBy(p => p.Category, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var priced = g.Where(p => p.Price is > 0m).Select(p => p.Price!.Value).ToList();
                return new CategoryPricingSummaryDto(
                    g.Key,
                    g.Count(),
                    g.Count(p => p.IsIncomplete),
                    g.Sum(p => p.StockQuantity),
                    priced.Count > 0 ? priced.Min() : 0m,
                    priced.Count > 0 ? priced.Max() : 0m,
                    priced.Count > 0 ? Math.Round(priced.Average(), 2, MidpointRounding.AwayFromZero) : 0m);
            })
            .ToList();
    }
}

public sealed class SearchCatalogHandler(ICommerceStore store)
{
    public async Task<IReadOnlyList<ProductSummaryDto>> HandleAsync(
        SearchCatalogQuery query,
        CancellationToken cancellationToken = default)
    {
        var products = await store.GetProductsAsync(query.OrganizationId, cancellationToken);
        return products
            .Where(p => !query.OnlyActive || p.IsActive)
            .Where(p => string.IsNullOrWhiteSpace(query.Category) ||
                        string.Equals(p.Category, query.Category, StringComparison.OrdinalIgnoreCase))
            .Where(p => string.IsNullOrWhiteSpace(query.SearchTerm) ||
                        p.Sku.Contains(query.SearchTerm, StringComparison.OrdinalIgnoreCase) ||
                        p.Name.Contains(query.SearchTerm, StringComparison.OrdinalIgnoreCase) ||
                        (p.Description?.Contains(query.SearchTerm, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderBy(p => p.Sku, StringComparer.OrdinalIgnoreCase)
            .Select(p => new ProductSummaryDto(
                p.Id,
                p.OrganizationId,
                p.Sku,
                p.Name,
                p.Category,
                p.Description,
                p.Price,
                p.StockQuantity,
                p.Brand,
                p.ImageUrl,
                p.IsActive,
                p.IsIncomplete,
                p.GetMissingFields()))
            .ToList();
    }
}
