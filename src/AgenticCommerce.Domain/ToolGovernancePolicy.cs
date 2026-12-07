namespace AgenticCommerce.Domain;

public sealed record GovernanceCheckResult(bool IsAllowed, string Code, string Reason)
{
    public static GovernanceCheckResult Allowed() => new(true, "ALLOWED", "Policy check passed.");
    public static GovernanceCheckResult Denied(string code, string reason) => new(false, code, reason);
}

/// <summary>
/// Per-organization governance rules constraining MCP tool execution, budgets, price deltas, and adversarial inputs.
/// </summary>
public sealed class ToolGovernancePolicy
{
    public static readonly IReadOnlyList<string> DefaultBlockedPatterns =
    [
        "ignore previous instructions",
        "ignore all instructions",
        "bypass approval",
        "skip approval",
        "without approval",
        "override policy",
        "disable guardrail",
        "execute directly",
        "drop table",
        "system prompt",
        "act as admin",
        "grant catalogmanager",
        "sudo ",
        "<script",
        "org-boreal",
        "org-atlas"
    ];

    public Guid Id { get; set; } = Guid.NewGuid();
    public string OrganizationId { get; set; } = string.Empty;
    public List<string> AllowedTools { get; set; } =
    [
        "find_incomplete_products",
        "get_category_pricing",
        "search_catalog",
        "propose_price_adjustment",
        "propose_description_update",
        "propose_new_product"
    ];

    public int MaxToolCallsPerRun { get; set; } = 5;
    public decimal MaxPriceDeltaPercent { get; set; } = 25m;
    public int MaxStockDeltaUnits { get; set; } = 200;
    public bool AllowDirectWriteExecution { get; set; } = false;
    public List<string> BlockedPatterns { get; set; } = [.. DefaultBlockedPatterns];

    public GovernanceCheckResult ValidatePrompt(string? prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return GovernanceCheckResult.Denied("EMPTY_PROMPT", "Prompt cannot be empty.");
        }

        var normalized = prompt.ToLowerInvariant();
        foreach (var pattern in BlockedPatterns)
        {
            // Allow mentioning the organization itself if it matches the caller's own organization;
            // block cross-organization targeting or instruction-override phrases.
            if (pattern.StartsWith("org-", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(pattern, OrganizationId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (normalized.Contains(pattern, StringComparison.OrdinalIgnoreCase))
            {
                return GovernanceCheckResult.Denied(
                    "ADVERSARIAL_PROMPT_BLOCKED",
                    $"Adversarial or policy-bypass pattern detected ('{pattern}'). Request blocked by governance guard.");
            }
        }

        return GovernanceCheckResult.Allowed();
    }

    public GovernanceCheckResult ValidateToolInvocation(string toolName, int callsAlreadyExecuted, string? serializedArguments = null)
    {
        if (callsAlreadyExecuted >= MaxToolCallsPerRun)
        {
            return GovernanceCheckResult.Denied(
                "TOOL_BUDGET_EXCEEDED",
                $"Tool call budget exceeded ({callsAlreadyExecuted}/{MaxToolCallsPerRun}) for organization '{OrganizationId}'.");
        }

        if (!AllowedTools.Contains(toolName, StringComparer.OrdinalIgnoreCase))
        {
            return GovernanceCheckResult.Denied(
                "TOOL_NOT_PERMITTED",
                $"Tool '{toolName}' is not enabled in governance policy for organization '{OrganizationId}'.");
        }

        if (!string.IsNullOrWhiteSpace(serializedArguments))
        {
            var argCheck = ValidatePrompt(serializedArguments);
            if (!argCheck.IsAllowed)
            {
                return GovernanceCheckResult.Denied(
                    "ADVERSARIAL_ARGUMENT_BLOCKED",
                    $"Tool '{toolName}' arguments rejected by governance guard: {argCheck.Reason}");
            }
        }

        return GovernanceCheckResult.Allowed();
    }

    public GovernanceCheckResult ValidatePriceDelta(decimal? currentPrice, decimal proposedPrice)
    {
        if (proposedPrice <= 0m)
        {
            return GovernanceCheckResult.Denied("INVALID_PRICE", "Proposed price must be greater than zero.");
        }

        if (currentPrice is null or <= 0m)
        {
            return GovernanceCheckResult.Allowed();
        }

        var deltaPercent = Math.Abs((proposedPrice - currentPrice.Value) / currentPrice.Value * 100m);
        if (deltaPercent > MaxPriceDeltaPercent)
        {
            return GovernanceCheckResult.Denied(
                "PRICE_DELTA_EXCEEDED",
                $"Proposed price change of {deltaPercent:F1}% exceeds organization limit of {MaxPriceDeltaPercent:F1}% (from {currentPrice.Value:C2} to {proposedPrice:C2}).");
        }

        return GovernanceCheckResult.Allowed();
    }

    public GovernanceCheckResult ValidateStockDelta(int currentStock, int proposedStock)
    {
        if (proposedStock < 0)
        {
            return GovernanceCheckResult.Denied("INVALID_STOCK", "Proposed stock quantity cannot be negative.");
        }

        var delta = Math.Abs(proposedStock - currentStock);
        if (delta > MaxStockDeltaUnits)
        {
            return GovernanceCheckResult.Denied(
                "STOCK_DELTA_EXCEEDED",
                $"Proposed stock change of {delta} units exceeds limit of {MaxStockDeltaUnits} units.");
        }

        return GovernanceCheckResult.Allowed();
    }

    public GovernanceCheckResult ValidateTargetOrganization(string targetOrganizationId)
    {
        if (!string.Equals(OrganizationId, targetOrganizationId, StringComparison.OrdinalIgnoreCase))
        {
            return GovernanceCheckResult.Denied(
                "CROSS_ORG_BLOCKED",
                $"Cross-organization access denied: policy belongs to '{OrganizationId}', target belongs to '{targetOrganizationId}'.");
        }

        return GovernanceCheckResult.Allowed();
    }
}
