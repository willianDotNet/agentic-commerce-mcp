namespace AgenticCommerce.Domain;

/// <summary>
/// Represents a product SKU belonging to a specific retail organization.
/// </summary>
public sealed class Product
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string OrganizationId { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal? Price { get; set; }
    public int StockQuantity { get; set; }
    public string? ImageUrl { get; set; }
    public string? Brand { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public IReadOnlyList<string> GetMissingFields()
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(Description))
        {
            missing.Add("Description");
        }

        if (Price is null or <= 0m)
        {
            missing.Add("Price");
        }

        if (string.IsNullOrWhiteSpace(ImageUrl))
        {
            missing.Add("ImageUrl");
        }

        if (string.IsNullOrWhiteSpace(Brand))
        {
            missing.Add("Brand");
        }

        return missing;
    }

    public bool IsIncomplete => GetMissingFields().Count > 0;

    public void UpdateDescription(string description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            throw new BusinessRuleException("Product description cannot be empty.");
        }

        Description = description.Trim();
        UpdatedAtUtc = DateTimeOffset.UtcNow;
    }

    public void AdjustPrice(decimal newPrice)
    {
        if (newPrice <= 0m)
        {
            throw new BusinessRuleException("Product price must be greater than zero.");
        }

        Price = Math.Round(newPrice, 2, MidpointRounding.AwayFromZero);
        UpdatedAtUtc = DateTimeOffset.UtcNow;
    }

    public void AdjustStock(int newStockQuantity)
    {
        if (newStockQuantity < 0)
        {
            throw new BusinessRuleException("Stock quantity cannot be negative.");
        }

        StockQuantity = newStockQuantity;
        UpdatedAtUtc = DateTimeOffset.UtcNow;
    }
}
