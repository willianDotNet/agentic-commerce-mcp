using AgenticCommerce.Application.Abstractions;
using AgenticCommerce.Domain;

namespace AgenticCommerce.Application.CQRS;

public sealed record CreateProductCommand(Guid ProposalId, ActorContext Actor);

public sealed record UpdateDescriptionCommand(Guid ProposalId, ActorContext Actor);

public sealed record AdjustPriceStockCommand(Guid ProposalId, ActorContext Actor);

public sealed record CommandExecutionResult(
    Guid ProposalId,
    Guid ProductId,
    string Sku,
    ProposalStatus Status,
    string Summary);

internal static class WriteCommandGuard
{
    public static async Task<ActionProposal> ValidateApprovedProposalAsync(
        ICommerceStore store,
        ICommerceTelemetry telemetry,
        Guid proposalId,
        ActorContext actor,
        ProposalType[] expectedTypes,
        CancellationToken cancellationToken)
    {
        var proposal = await store.GetProposalByIdAsync(proposalId, cancellationToken)
            ?? throw new NotFoundException($"Proposal '{proposalId}' was not found.");

        if (!string.Equals(proposal.OrganizationId, actor.OrganizationId, StringComparison.OrdinalIgnoreCase))
        {
            await store.AddAuditEntryAsync(new AgentAuditEntry
            {
                OrganizationId = proposal.OrganizationId,
                AgentRunId = proposal.AgentRunId ?? "manual-review",
                Actor = actor.UserId,
                ActorRole = actor.Role,
                EventType = "UnauthorizedAccessAttempt",
                ActionDetail = $"Cross-organization execution attempt by '{actor.UserId}' ({actor.OrganizationId}) on proposal {proposal.Id}.",
                Outcome = "Denied"
            }, cancellationToken);
            await store.SaveChangesAsync(cancellationToken);
            telemetry.RecordGuardrailBlock(actor.OrganizationId, "CROSS_ORG_EXECUTION");
            throw new ForbiddenAccessException($"Cross-organization operation denied for '{actor.OrganizationId}'.");
        }

        if (!actor.CanApproveProposals)
        {
            await store.AddAuditEntryAsync(new AgentAuditEntry
            {
                OrganizationId = actor.OrganizationId,
                AgentRunId = proposal.AgentRunId ?? "manual-review",
                Actor = actor.UserId,
                ActorRole = actor.Role,
                EventType = "UnauthorizedAccessAttempt",
                ActionDetail = $"Insufficient role '{actor.Role}' attempted to execute proposal {proposal.Id}.",
                Outcome = "Denied"
            }, cancellationToken);
            await store.SaveChangesAsync(cancellationToken);
            telemetry.RecordGuardrailBlock(actor.OrganizationId, "INSUFFICIENT_ROLE");
            throw new ForbiddenAccessException($"Role '{actor.Role}' is not authorized to approve or execute catalog mutations.");
        }

        if (!expectedTypes.Contains(proposal.Type))
        {
            throw new BusinessRuleException($"Proposal {proposal.Id} has type '{proposal.Type}' which is incompatible with this command.");
        }

        if (proposal.Status != ProposalStatus.Approved)
        {
            throw new BusinessRuleException($"Proposal {proposal.Id} must be explicitly approved before CQRS execution. Current status: {proposal.Status}.");
        }

        return proposal;
    }
}

public sealed class CreateProductHandler(ICommerceStore store, ICommerceTelemetry telemetry)
{
    public async Task<CommandExecutionResult> HandleAsync(
        CreateProductCommand command,
        CancellationToken cancellationToken = default)
    {
        var proposal = await WriteCommandGuard.ValidateApprovedProposalAsync(
            store, telemetry, command.ProposalId, command.Actor, [ProposalType.CreateProduct], cancellationToken);

        var payload = proposal.DeserializePayload<CreateProductPayload>();
        var existing = await store.GetProductBySkuAsync(proposal.OrganizationId, payload.Sku, cancellationToken);
        if (existing is not null)
        {
            throw new BusinessRuleException($"SKU '{payload.Sku}' already exists in organization '{proposal.OrganizationId}'.");
        }

        var product = new Product
        {
            OrganizationId = proposal.OrganizationId,
            Sku = payload.Sku.Trim().ToUpperInvariant(),
            Name = payload.Name.Trim(),
            Category = payload.Category.Trim(),
            Description = payload.Description?.Trim(),
            Price = Math.Round(payload.Price, 2, MidpointRounding.AwayFromZero),
            StockQuantity = payload.StockQuantity,
            Brand = payload.Brand?.Trim(),
            ImageUrl = payload.ImageUrl?.Trim(),
            IsActive = true,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };

        await store.AddProductAsync(product, cancellationToken);
        proposal.TargetProductId = product.Id;
        proposal.MarkExecuted();

        await store.AddAuditEntryAsync(new AgentAuditEntry
        {
            OrganizationId = proposal.OrganizationId,
            AgentRunId = proposal.AgentRunId ?? "manual-review",
            Actor = command.Actor.UserId,
            ActorRole = command.Actor.Role,
            EventType = "ProposalExecuted",
            ToolName = "CreateProductCommand",
            ActionDetail = $"Created product '{product.Sku}' ({product.Name}) via approved proposal {proposal.Id}.",
            Outcome = "Success"
        }, cancellationToken);

        await store.SaveChangesAsync(cancellationToken);

        return new CommandExecutionResult(proposal.Id, product.Id, product.Sku, proposal.Status, $"Product {product.Sku} created.");
    }
}

public sealed class UpdateDescriptionHandler(ICommerceStore store, ICommerceTelemetry telemetry)
{
    public async Task<CommandExecutionResult> HandleAsync(
        UpdateDescriptionCommand command,
        CancellationToken cancellationToken = default)
    {
        var proposal = await WriteCommandGuard.ValidateApprovedProposalAsync(
            store, telemetry, command.ProposalId, command.Actor, [ProposalType.UpdateDescription], cancellationToken);

        var payload = proposal.DeserializePayload<UpdateDescriptionPayload>();
        var product = await store.GetProductByIdAsync(payload.ProductId, cancellationToken)
            ?? throw new NotFoundException($"Target product '{payload.ProductId}' was not found.");

        if (!string.Equals(product.OrganizationId, proposal.OrganizationId, StringComparison.OrdinalIgnoreCase))
        {
            throw new ForbiddenAccessException("Product belongs to a different organization.");
        }

        product.UpdateDescription(payload.ProposedDescription);
        proposal.MarkExecuted();

        await store.AddAuditEntryAsync(new AgentAuditEntry
        {
            OrganizationId = proposal.OrganizationId,
            AgentRunId = proposal.AgentRunId ?? "manual-review",
            Actor = command.Actor.UserId,
            ActorRole = command.Actor.Role,
            EventType = "ProposalExecuted",
            ToolName = "UpdateDescriptionCommand",
            ActionDetail = $"Updated description for '{product.Sku}' via approved proposal {proposal.Id}.",
            Outcome = "Success"
        }, cancellationToken);

        await store.SaveChangesAsync(cancellationToken);

        return new CommandExecutionResult(proposal.Id, product.Id, product.Sku, proposal.Status, $"Description updated for {product.Sku}.");
    }
}

public sealed class AdjustPriceStockHandler(ICommerceStore store, ICommerceTelemetry telemetry)
{
    public async Task<CommandExecutionResult> HandleAsync(
        AdjustPriceStockCommand command,
        CancellationToken cancellationToken = default)
    {
        var proposal = await WriteCommandGuard.ValidateApprovedProposalAsync(
            store,
            telemetry,
            command.ProposalId,
            command.Actor,
            [ProposalType.AdjustPrice, ProposalType.AdjustStock],
            cancellationToken);

        var product = await store.GetProductByIdAsync(proposal.TargetProductId ?? Guid.Empty, cancellationToken)
            ?? throw new NotFoundException($"Target product '{proposal.TargetProductId}' was not found.");

        if (!string.Equals(product.OrganizationId, proposal.OrganizationId, StringComparison.OrdinalIgnoreCase))
        {
            throw new ForbiddenAccessException("Product belongs to a different organization.");
        }

        string detail;
        if (proposal.Type == ProposalType.AdjustPrice)
        {
            var payload = proposal.DeserializePayload<AdjustPricePayload>();
            product.AdjustPrice(payload.ProposedPrice);
            detail = $"Adjusted price for '{product.Sku}' from {payload.CurrentPrice:C2} to {payload.ProposedPrice:C2}.";
        }
        else
        {
            var payload = proposal.DeserializePayload<AdjustStockPayload>();
            product.AdjustStock(payload.ProposedStock);
            detail = $"Adjusted stock for '{product.Sku}' from {payload.CurrentStock} to {payload.ProposedStock} units.";
        }

        proposal.MarkExecuted();

        await store.AddAuditEntryAsync(new AgentAuditEntry
        {
            OrganizationId = proposal.OrganizationId,
            AgentRunId = proposal.AgentRunId ?? "manual-review",
            Actor = command.Actor.UserId,
            ActorRole = command.Actor.Role,
            EventType = "ProposalExecuted",
            ToolName = "AdjustPriceStockCommand",
            ActionDetail = $"{detail} (proposal {proposal.Id}).",
            Outcome = "Success"
        }, cancellationToken);

        await store.SaveChangesAsync(cancellationToken);

        return new CommandExecutionResult(proposal.Id, product.Id, product.Sku, proposal.Status, detail);
    }
}
