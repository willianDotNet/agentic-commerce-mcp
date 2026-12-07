using AgenticCommerce.Domain;

namespace AgenticCommerce.Application.Abstractions;

/// <summary>
/// Persistence abstraction for catalog products, governed proposals, policies, and audit entries.
/// </summary>
public interface ICommerceStore
{
    Task<IReadOnlyList<Product>> GetProductsAsync(string organizationId, CancellationToken cancellationToken = default);
    Task<Product?> GetProductByIdAsync(Guid productId, CancellationToken cancellationToken = default);
    Task<Product?> GetProductBySkuAsync(string organizationId, string sku, CancellationToken cancellationToken = default);
    Task AddProductAsync(Product product, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ActionProposal>> GetProposalsAsync(string organizationId, ProposalStatus? status = null, CancellationToken cancellationToken = default);
    Task<ActionProposal?> GetProposalByIdAsync(Guid proposalId, CancellationToken cancellationToken = default);
    Task AddProposalAsync(ActionProposal proposal, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AgentAuditEntry>> GetAuditEntriesAsync(string organizationId, int limit = 100, CancellationToken cancellationToken = default);
    Task AddAuditEntryAsync(AgentAuditEntry entry, CancellationToken cancellationToken = default);

    Task<ToolGovernancePolicy> GetPolicyAsync(string organizationId, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
