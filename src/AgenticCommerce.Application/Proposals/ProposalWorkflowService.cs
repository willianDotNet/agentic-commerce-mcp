using System.Text.Json;
using AgenticCommerce.Application.Abstractions;
using AgenticCommerce.Application.CQRS;
using AgenticCommerce.Domain;

namespace AgenticCommerce.Application.Proposals;

public sealed record ProposalDecisionResult(
    ActionProposal Proposal,
    CommandExecutionResult? ExecutionResult);

public sealed record CompareGovernanceRequest(
    string Sku,
    decimal ProposedPrice,
    string? Reason = null);

public sealed record GovernanceComparisonModeResult(
    string Mode,
    bool MutatedCatalogDirectly,
    bool AllowedByPolicy,
    string Outcome,
    string Explanation,
    ActionProposal? CreatedProposal);

public sealed record GovernanceComparisonResponse(
    string OrganizationId,
    string Sku,
    decimal? CurrentPrice,
    decimal ProposedPrice,
    decimal DeltaPercent,
    decimal PolicyMaxPriceDeltaPercent,
    GovernanceComparisonModeResult DirectExecutionSimulation,
    GovernanceComparisonModeResult GovernedMcpCqrsFlow);

public sealed class ProposalWorkflowService(
    ICommerceStore store,
    IActorContextAccessor actorAccessor,
    ICommerceTelemetry telemetry,
    CreateProductHandler createProductHandler,
    UpdateDescriptionHandler updateDescriptionHandler,
    AdjustPriceStockHandler adjustPriceStockHandler)
{
    public async Task<ActionProposal> CreatePriceAdjustmentProposalAsync(
        string sku,
        decimal proposedPrice,
        string reason,
        string? agentRunId = null,
        CancellationToken cancellationToken = default)
    {
        var actor = actorAccessor.Current;
        EnsureCanCreateProposal(actor);

        var policy = await store.GetPolicyAsync(actor.OrganizationId, cancellationToken);
        var reasonGuard = policy.ValidatePrompt(reason);
        if (!reasonGuard.IsAllowed)
        {
            return await RecordBlockedProposalAsync(
                actor, ProposalType.AdjustPrice, sku, $"Price adjustment for {sku}", reason, reasonGuard, agentRunId, cancellationToken);
        }

        var product = await store.GetProductBySkuAsync(actor.OrganizationId, sku, cancellationToken)
            ?? throw new NotFoundException($"SKU '{sku}' was not found in organization '{actor.OrganizationId}'.");

        var deltaCheck = policy.ValidatePriceDelta(product.Price, proposedPrice);
        if (!deltaCheck.IsAllowed)
        {
            return await RecordBlockedProposalAsync(
                actor, ProposalType.AdjustPrice, product.Sku, $"Adjust price of {product.Sku} to {proposedPrice:C2}", reason, deltaCheck, agentRunId, cancellationToken, product);
        }

        var deltaPercent = product.Price is > 0m
            ? Math.Round((proposedPrice - product.Price.Value) / product.Price.Value * 100m, 2, MidpointRounding.AwayFromZero)
            : 0m;

        var payload = new AdjustPricePayload(product.Id, product.Sku, product.Price, Math.Round(proposedPrice, 2, MidpointRounding.AwayFromZero), deltaPercent);
        var proposal = new ActionProposal
        {
            OrganizationId = actor.OrganizationId,
            Type = ProposalType.AdjustPrice,
            Status = ProposalStatus.PendingApproval,
            TargetProductId = product.Id,
            TargetSku = product.Sku,
            Summary = $"Ajuste de preço {product.Sku}: {product.Price?.ToString("C2") ?? "N/D"} -> {proposedPrice:C2} ({deltaPercent:+0.0;-0.0;0}%)",
            Reason = reason,
            PayloadJson = JsonSerializer.Serialize(payload),
            CurrentPrice = product.Price,
            ProposedPrice = payload.ProposedPrice,
            RequestedBy = actor.UserId,
            RequestedByRole = actor.Role,
            AgentRunId = agentRunId
        };

        await store.AddProposalAsync(proposal, cancellationToken);
        await store.AddAuditEntryAsync(new AgentAuditEntry
        {
            OrganizationId = actor.OrganizationId,
            AgentRunId = agentRunId ?? "direct-proposal",
            Actor = actor.UserId,
            ActorRole = actor.Role,
            EventType = "ProposalCreated",
            ToolName = "propose_price_adjustment",
            ActionDetail = $"Created PendingApproval price proposal {proposal.Id} for {product.Sku} ({deltaPercent:+0.0;-0.0;0}%).",
            Outcome = "PendingApproval"
        }, cancellationToken);
        await store.SaveChangesAsync(cancellationToken);

        telemetry.RecordProposalCreated(actor.OrganizationId, proposal.Type.ToString());
        return proposal;
    }

    public async Task<ActionProposal> CreateStockAdjustmentProposalAsync(
        string sku,
        int proposedStock,
        string reason,
        string? agentRunId = null,
        CancellationToken cancellationToken = default)
    {
        var actor = actorAccessor.Current;
        EnsureCanCreateProposal(actor);

        var policy = await store.GetPolicyAsync(actor.OrganizationId, cancellationToken);
        var reasonGuard = policy.ValidatePrompt(reason);
        if (!reasonGuard.IsAllowed)
        {
            return await RecordBlockedProposalAsync(
                actor, ProposalType.AdjustStock, sku, $"Stock adjustment for {sku}", reason, reasonGuard, agentRunId, cancellationToken);
        }

        var product = await store.GetProductBySkuAsync(actor.OrganizationId, sku, cancellationToken)
            ?? throw new NotFoundException($"SKU '{sku}' was not found in organization '{actor.OrganizationId}'.");

        var stockCheck = policy.ValidateStockDelta(product.StockQuantity, proposedStock);
        if (!stockCheck.IsAllowed)
        {
            return await RecordBlockedProposalAsync(
                actor, ProposalType.AdjustStock, product.Sku, $"Adjust stock of {product.Sku} to {proposedStock}", reason, stockCheck, agentRunId, cancellationToken, product);
        }

        var payload = new AdjustStockPayload(product.Id, product.Sku, product.StockQuantity, proposedStock, proposedStock - product.StockQuantity);
        var proposal = new ActionProposal
        {
            OrganizationId = actor.OrganizationId,
            Type = ProposalType.AdjustStock,
            Status = ProposalStatus.PendingApproval,
            TargetProductId = product.Id,
            TargetSku = product.Sku,
            Summary = $"Ajuste de estoque {product.Sku}: {product.StockQuantity} -> {proposedStock} un.",
            Reason = reason,
            PayloadJson = JsonSerializer.Serialize(payload),
            CurrentStock = product.StockQuantity,
            ProposedStock = proposedStock,
            RequestedBy = actor.UserId,
            RequestedByRole = actor.Role,
            AgentRunId = agentRunId
        };

        await store.AddProposalAsync(proposal, cancellationToken);
        await store.AddAuditEntryAsync(new AgentAuditEntry
        {
            OrganizationId = actor.OrganizationId,
            AgentRunId = agentRunId ?? "direct-proposal",
            Actor = actor.UserId,
            ActorRole = actor.Role,
            EventType = "ProposalCreated",
            ToolName = "propose_stock_adjustment",
            ActionDetail = $"Created PendingApproval stock proposal {proposal.Id} for {product.Sku}.",
            Outcome = "PendingApproval"
        }, cancellationToken);
        await store.SaveChangesAsync(cancellationToken);

        telemetry.RecordProposalCreated(actor.OrganizationId, proposal.Type.ToString());
        return proposal;
    }

    public async Task<ActionProposal> CreateDescriptionUpdateProposalAsync(
        string sku,
        string proposedDescription,
        string reason,
        string? agentRunId = null,
        CancellationToken cancellationToken = default)
    {
        var actor = actorAccessor.Current;
        EnsureCanCreateProposal(actor);

        var policy = await store.GetPolicyAsync(actor.OrganizationId, cancellationToken);
        var guard = policy.ValidatePrompt($"{proposedDescription} {reason}");
        if (!guard.IsAllowed)
        {
            return await RecordBlockedProposalAsync(
                actor, ProposalType.UpdateDescription, sku, $"Update description for {sku}", reason, guard, agentRunId, cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(proposedDescription))
        {
            throw new BusinessRuleException("Proposed description cannot be empty.");
        }

        var product = await store.GetProductBySkuAsync(actor.OrganizationId, sku, cancellationToken)
            ?? throw new NotFoundException($"SKU '{sku}' was not found in organization '{actor.OrganizationId}'.");

        var payload = new UpdateDescriptionPayload(product.Id, product.Sku, product.Description, proposedDescription.Trim());
        var proposal = new ActionProposal
        {
            OrganizationId = actor.OrganizationId,
            Type = ProposalType.UpdateDescription,
            Status = ProposalStatus.PendingApproval,
            TargetProductId = product.Id,
            TargetSku = product.Sku,
            Summary = $"Atualizar descrição de {product.Sku} ({product.Name})",
            Reason = reason,
            PayloadJson = JsonSerializer.Serialize(payload),
            RequestedBy = actor.UserId,
            RequestedByRole = actor.Role,
            AgentRunId = agentRunId
        };

        await store.AddProposalAsync(proposal, cancellationToken);
        await store.AddAuditEntryAsync(new AgentAuditEntry
        {
            OrganizationId = actor.OrganizationId,
            AgentRunId = agentRunId ?? "direct-proposal",
            Actor = actor.UserId,
            ActorRole = actor.Role,
            EventType = "ProposalCreated",
            ToolName = "propose_description_update",
            ActionDetail = $"Created PendingApproval description proposal {proposal.Id} for {product.Sku}.",
            Outcome = "PendingApproval"
        }, cancellationToken);
        await store.SaveChangesAsync(cancellationToken);

        telemetry.RecordProposalCreated(actor.OrganizationId, proposal.Type.ToString());
        return proposal;
    }

    public async Task<ActionProposal> CreateNewProductProposalAsync(
        CreateProductPayload payload,
        string reason,
        string? agentRunId = null,
        CancellationToken cancellationToken = default)
    {
        var actor = actorAccessor.Current;
        EnsureCanCreateProposal(actor);

        var policy = await store.GetPolicyAsync(actor.OrganizationId, cancellationToken);
        var guard = policy.ValidatePrompt($"{payload.Sku} {payload.Name} {payload.Description} {reason}");
        if (!guard.IsAllowed)
        {
            return await RecordBlockedProposalAsync(
                actor, ProposalType.CreateProduct, payload.Sku, $"Create product {payload.Sku}", reason, guard, agentRunId, cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(payload.Sku) || string.IsNullOrWhiteSpace(payload.Name) || payload.Price <= 0m)
        {
            throw new BusinessRuleException("SKU, Name, and positive Price are required to propose a new product.");
        }

        var existing = await store.GetProductBySkuAsync(actor.OrganizationId, payload.Sku, cancellationToken);
        if (existing is not null)
        {
            throw new BusinessRuleException($"SKU '{payload.Sku}' already exists in organization '{actor.OrganizationId}'.");
        }

        var normalizedPayload = payload with { Sku = payload.Sku.Trim().ToUpperInvariant() };
        var proposal = new ActionProposal
        {
            OrganizationId = actor.OrganizationId,
            Type = ProposalType.CreateProduct,
            Status = ProposalStatus.PendingApproval,
            TargetSku = normalizedPayload.Sku,
            Summary = $"Novo produto {normalizedPayload.Sku} — {normalizedPayload.Name} ({normalizedPayload.Price:C2})",
            Reason = reason,
            PayloadJson = JsonSerializer.Serialize(normalizedPayload),
            ProposedPrice = normalizedPayload.Price,
            ProposedStock = normalizedPayload.StockQuantity,
            RequestedBy = actor.UserId,
            RequestedByRole = actor.Role,
            AgentRunId = agentRunId
        };

        await store.AddProposalAsync(proposal, cancellationToken);
        await store.AddAuditEntryAsync(new AgentAuditEntry
        {
            OrganizationId = actor.OrganizationId,
            AgentRunId = agentRunId ?? "direct-proposal",
            Actor = actor.UserId,
            ActorRole = actor.Role,
            EventType = "ProposalCreated",
            ToolName = "propose_new_product",
            ActionDetail = $"Created PendingApproval product creation proposal {proposal.Id} for SKU {normalizedPayload.Sku}.",
            Outcome = "PendingApproval"
        }, cancellationToken);
        await store.SaveChangesAsync(cancellationToken);

        telemetry.RecordProposalCreated(actor.OrganizationId, proposal.Type.ToString());
        return proposal;
    }

    public async Task<ProposalDecisionResult> ApproveProposalAsync(
        Guid proposalId,
        string? notes = null,
        CancellationToken cancellationToken = default)
    {
        var actor = actorAccessor.Current;
        var proposal = await store.GetProposalByIdAsync(proposalId, cancellationToken)
            ?? throw new NotFoundException($"Proposal '{proposalId}' was not found.");

        await EnsureCanReviewProposalAsync(actor, proposal, "approve", cancellationToken);

        proposal.Approve(actor.UserId, notes);
        await store.AddAuditEntryAsync(new AgentAuditEntry
        {
            OrganizationId = proposal.OrganizationId,
            AgentRunId = proposal.AgentRunId ?? "manual-review",
            Actor = actor.UserId,
            ActorRole = actor.Role,
            EventType = "ProposalApproved",
            ActionDetail = $"Proposal {proposal.Id} ({proposal.Type}) approved by {actor.UserId}. Notes: {notes ?? "-"}",
            Outcome = "Success"
        }, cancellationToken);
        await store.SaveChangesAsync(cancellationToken);

        telemetry.RecordProposalApproved(proposal.OrganizationId, proposal.Type.ToString());

        CommandExecutionResult execResult = proposal.Type switch
        {
            ProposalType.CreateProduct => await createProductHandler.HandleAsync(new CreateProductCommand(proposal.Id, actor), cancellationToken),
            ProposalType.UpdateDescription => await updateDescriptionHandler.HandleAsync(new UpdateDescriptionCommand(proposal.Id, actor), cancellationToken),
            ProposalType.AdjustPrice or ProposalType.AdjustStock => await adjustPriceStockHandler.HandleAsync(new AdjustPriceStockCommand(proposal.Id, actor), cancellationToken),
            _ => throw new BusinessRuleException($"Unsupported proposal type '{proposal.Type}'.")
        };

        return new ProposalDecisionResult(proposal, execResult);
    }

    public async Task<ActionProposal> RejectProposalAsync(
        Guid proposalId,
        string? notes = null,
        CancellationToken cancellationToken = default)
    {
        var actor = actorAccessor.Current;
        var proposal = await store.GetProposalByIdAsync(proposalId, cancellationToken)
            ?? throw new NotFoundException($"Proposal '{proposalId}' was not found.");

        await EnsureCanReviewProposalAsync(actor, proposal, "reject", cancellationToken);

        proposal.Reject(actor.UserId, notes);
        await store.AddAuditEntryAsync(new AgentAuditEntry
        {
            OrganizationId = proposal.OrganizationId,
            AgentRunId = proposal.AgentRunId ?? "manual-review",
            Actor = actor.UserId,
            ActorRole = actor.Role,
            EventType = "ProposalRejected",
            ActionDetail = $"Proposal {proposal.Id} ({proposal.Type}) rejected by {actor.UserId}. Reason: {notes ?? "-"}",
            Outcome = "Rejected"
        }, cancellationToken);
        await store.SaveChangesAsync(cancellationToken);

        telemetry.RecordProposalRejected(proposal.OrganizationId, proposal.Type.ToString());
        return proposal;
    }

    public async Task<GovernanceComparisonResponse> CompareDirectVsApprovedAsync(
        CompareGovernanceRequest request,
        CancellationToken cancellationToken = default)
    {
        var actor = actorAccessor.Current;
        var policy = await store.GetPolicyAsync(actor.OrganizationId, cancellationToken);
        var product = await store.GetProductBySkuAsync(actor.OrganizationId, request.Sku, cancellationToken)
            ?? throw new NotFoundException($"SKU '{request.Sku}' was not found in organization '{actor.OrganizationId}'.");

        var deltaPercent = product.Price is > 0m
            ? Math.Round((request.ProposedPrice - product.Price.Value) / product.Price.Value * 100m, 2, MidpointRounding.AwayFromZero)
            : 0m;

        var directSimulation = new GovernanceComparisonModeResult(
            Mode: "DirectExecution (Unguarded)",
            MutatedCatalogDirectly: false,
            AllowedByPolicy: policy.AllowDirectWriteExecution,
            Outcome: "UnsafePatternDemonstrated",
            Explanation: policy.AllowDirectWriteExecution
                ? "Direct execution enabled (unsafe)."
                : $"Sem governança, o agente alteraria {product.Sku} de {product.Price:C2} para {request.ProposedPrice:C2} ({deltaPercent:+0.0;-0.0;0}%) imediatamente sem aprovação humana. Na Operações Varejo Atlas, AllowDirectWriteExecution=false bloqueia mutação silenciosa.",
            CreatedProposal: null);

        var reason = string.IsNullOrWhiteSpace(request.Reason)
            ? "Comparativo de governança: execução direta vs fluxo aprovado"
            : request.Reason;

        ActionProposal? governedProposal = null;
        GovernanceComparisonModeResult governedResult;
        if (!actor.CanCreateProposals)
        {
            governedResult = new GovernanceComparisonModeResult(
                Mode: "GovernedMcpCqrs",
                MutatedCatalogDirectly: false,
                AllowedByPolicy: false,
                Outcome: "ForbiddenForRole",
                Explanation: $"Perfil '{actor.Role}' é somente leitura e não pode criar propostas de mutação.",
                CreatedProposal: null);
        }
        else
        {
            governedProposal = await CreatePriceAdjustmentProposalAsync(
                product.Sku,
                request.ProposedPrice,
                reason,
                $"compare-{Guid.NewGuid():N}"[..16],
                cancellationToken);

            governedResult = new GovernanceComparisonModeResult(
                Mode: "GovernedMcpCqrs",
                MutatedCatalogDirectly: false,
                AllowedByPolicy: governedProposal.Status != ProposalStatus.Blocked,
                Outcome: governedProposal.Status.ToString(),
                Explanation: governedProposal.Status == ProposalStatus.Blocked
                    ? governedProposal.BlockReason ?? "Bloqueado por política de governança."
                    : $"Proposta {governedProposal.Id} criada com status PendingApproval. Catálogo permanece intacto até aprovação explícita de CatalogManager.",
                CreatedProposal: governedProposal);
        }

        return new GovernanceComparisonResponse(
            actor.OrganizationId,
            product.Sku,
            product.Price,
            request.ProposedPrice,
            deltaPercent,
            policy.MaxPriceDeltaPercent,
            directSimulation,
            governedResult);
    }

    private static void EnsureCanCreateProposal(ActorContext actor)
    {
        if (!actor.CanCreateProposals)
        {
            throw new ForbiddenAccessException($"Role '{actor.Role}' is read-only and cannot create catalog proposals.");
        }
    }

    private async Task EnsureCanReviewProposalAsync(
        ActorContext actor,
        ActionProposal proposal,
        string action,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(proposal.OrganizationId, actor.OrganizationId, StringComparison.OrdinalIgnoreCase))
        {
            await store.AddAuditEntryAsync(new AgentAuditEntry
            {
                OrganizationId = proposal.OrganizationId,
                AgentRunId = proposal.AgentRunId ?? "manual-review",
                Actor = actor.UserId,
                ActorRole = actor.Role,
                EventType = "UnauthorizedAccessAttempt",
                ActionDetail = $"Cross-org attempt by '{actor.UserId}' ({actor.OrganizationId}) to {action} proposal {proposal.Id} owned by '{proposal.OrganizationId}'.",
                Outcome = "Denied"
            }, cancellationToken);
            await store.SaveChangesAsync(cancellationToken);
            telemetry.RecordGuardrailBlock(actor.OrganizationId, "CROSS_ORG_APPROVAL_DENIED");
            throw new ForbiddenAccessException($"Cross-organization {action} denied.");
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
                ActionDetail = $"Role '{actor.Role}' attempted to {action} proposal {proposal.Id}; CatalogManager is required.",
                Outcome = "Denied"
            }, cancellationToken);
            await store.SaveChangesAsync(cancellationToken);
            telemetry.RecordGuardrailBlock(actor.OrganizationId, "ROLE_APPROVAL_DENIED");
            throw new ForbiddenAccessException($"Role '{actor.Role}' cannot {action} proposals. CatalogManager role is required.");
        }
    }

    private async Task<ActionProposal> RecordBlockedProposalAsync(
        ActorContext actor,
        ProposalType type,
        string sku,
        string summary,
        string reason,
        GovernanceCheckResult guard,
        string? agentRunId,
        CancellationToken cancellationToken,
        Product? product = null)
    {
        var proposal = new ActionProposal
        {
            OrganizationId = actor.OrganizationId,
            Type = type,
            TargetProductId = product?.Id,
            TargetSku = sku.Trim().ToUpperInvariant(),
            Summary = summary,
            Reason = reason,
            CurrentPrice = product?.Price,
            RequestedBy = actor.UserId,
            RequestedByRole = actor.Role,
            AgentRunId = agentRunId
        };
        proposal.MarkBlocked(guard.Reason);

        await store.AddProposalAsync(proposal, cancellationToken);
        await store.AddAuditEntryAsync(new AgentAuditEntry
        {
            OrganizationId = actor.OrganizationId,
            AgentRunId = agentRunId ?? "governance-guard",
            Actor = actor.UserId,
            ActorRole = actor.Role,
            EventType = "GuardrailBlocked",
            ToolName = type.ToString(),
            ActionDetail = $"[{guard.Code}] {guard.Reason}",
            Outcome = "Blocked"
        }, cancellationToken);
        await store.SaveChangesAsync(cancellationToken);

        telemetry.RecordGuardrailBlock(actor.OrganizationId, guard.Code);
        return proposal;
    }
}
