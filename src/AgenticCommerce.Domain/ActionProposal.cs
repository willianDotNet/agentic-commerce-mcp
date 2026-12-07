using System.Text.Json;

namespace AgenticCommerce.Domain;

public enum ProposalType
{
    CreateProduct = 1,
    UpdateDescription = 2,
    AdjustPrice = 3,
    AdjustStock = 4
}

public enum ProposalStatus
{
    PendingApproval = 1,
    Approved = 2,
    Rejected = 3,
    Executed = 4,
    Blocked = 5
}

public sealed record CreateProductPayload(
    string Sku,
    string Name,
    string Category,
    string? Description,
    decimal Price,
    int StockQuantity,
    string? Brand,
    string? ImageUrl);

public sealed record UpdateDescriptionPayload(
    Guid ProductId,
    string Sku,
    string? PreviousDescription,
    string ProposedDescription);

public sealed record AdjustPricePayload(
    Guid ProductId,
    string Sku,
    decimal? CurrentPrice,
    decimal ProposedPrice,
    decimal DeltaPercent);

public sealed record AdjustStockPayload(
    Guid ProductId,
    string Sku,
    int CurrentStock,
    int ProposedStock,
    int DeltaUnits);

/// <summary>
/// Represents a governed catalog mutation proposal awaiting human review.
/// </summary>
public sealed class ActionProposal
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string OrganizationId { get; set; } = string.Empty;
    public ProposalType Type { get; set; }
    public ProposalStatus Status { get; set; } = ProposalStatus.PendingApproval;
    public Guid? TargetProductId { get; set; }
    public string? TargetSku { get; set; }
    public string Summary { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public decimal? CurrentPrice { get; set; }
    public decimal? ProposedPrice { get; set; }
    public int? CurrentStock { get; set; }
    public int? ProposedStock { get; set; }
    public string RequestedBy { get; set; } = string.Empty;
    public string RequestedByRole { get; set; } = string.Empty;
    public string? AgentRunId { get; set; }
    public string? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAtUtc { get; set; }
    public string? ReviewNotes { get; set; }
    public string? BlockReason { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ExecutedAtUtc { get; set; }

    public T DeserializePayload<T>()
    {
        return JsonSerializer.Deserialize<T>(PayloadJson)
            ?? throw new BusinessRuleException($"Proposal {Id} has invalid payload for {typeof(T).Name}.");
    }

    public void Approve(string reviewerId, string? notes = null)
    {
        if (Status != ProposalStatus.PendingApproval)
        {
            throw new BusinessRuleException($"Only pending proposals can be approved. Current status: {Status}.");
        }

        Status = ProposalStatus.Approved;
        ReviewedBy = reviewerId;
        ReviewedAtUtc = DateTimeOffset.UtcNow;
        ReviewNotes = notes;
    }

    public void Reject(string reviewerId, string? notes = null)
    {
        if (Status != ProposalStatus.PendingApproval)
        {
            throw new BusinessRuleException($"Only pending proposals can be rejected. Current status: {Status}.");
        }

        Status = ProposalStatus.Rejected;
        ReviewedBy = reviewerId;
        ReviewedAtUtc = DateTimeOffset.UtcNow;
        ReviewNotes = notes;
    }

    public void MarkExecuted()
    {
        if (Status != ProposalStatus.Approved)
        {
            throw new BusinessRuleException($"Proposal {Id} must be approved before execution. Current status: {Status}.");
        }

        Status = ProposalStatus.Executed;
        ExecutedAtUtc = DateTimeOffset.UtcNow;
    }

    public void MarkBlocked(string reason)
    {
        Status = ProposalStatus.Blocked;
        BlockReason = reason;
        ReviewedAtUtc = DateTimeOffset.UtcNow;
    }
}
