using AgenticCommerce.Application.Abstractions;
using AgenticCommerce.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgenticCommerce.Infrastructure.Persistence;

public sealed class EfCommerceStore(CommerceDbContext dbContext) : ICommerceStore
{
    public async Task<IReadOnlyList<Product>> GetProductsAsync(string organizationId, CancellationToken cancellationToken = default)
    {
        return await dbContext.Products
            .Where(p => p.OrganizationId == organizationId)
            .OrderBy(p => p.Sku)
            .ToListAsync(cancellationToken);
    }

    public async Task<Product?> GetProductByIdAsync(Guid productId, CancellationToken cancellationToken = default)
    {
        return await dbContext.Products.FirstOrDefaultAsync(p => p.Id == productId, cancellationToken);
    }

    public async Task<Product?> GetProductBySkuAsync(string organizationId, string sku, CancellationToken cancellationToken = default)
    {
        var normalized = sku.Trim().ToUpperInvariant();
        return await dbContext.Products
            .FirstOrDefaultAsync(p => p.OrganizationId == organizationId && p.Sku.ToUpper() == normalized, cancellationToken);
    }

    public async Task AddProductAsync(Product product, CancellationToken cancellationToken = default)
    {
        await dbContext.Products.AddAsync(product, cancellationToken);
    }

    public async Task<IReadOnlyList<ActionProposal>> GetProposalsAsync(
        string organizationId,
        ProposalStatus? status = null,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.Proposals.Where(p => p.OrganizationId == organizationId);
        if (status.HasValue)
        {
            query = query.Where(p => p.Status == status.Value);
        }

        // Order in memory for DateTimeOffset compatibility across EF InMemory and Npgsql
        var list = await query.ToListAsync(cancellationToken);
        return list.OrderByDescending(p => p.CreatedAtUtc).ToList();
    }

    public async Task<ActionProposal?> GetProposalByIdAsync(Guid proposalId, CancellationToken cancellationToken = default)
    {
        return await dbContext.Proposals.FirstOrDefaultAsync(p => p.Id == proposalId, cancellationToken);
    }

    public async Task AddProposalAsync(ActionProposal proposal, CancellationToken cancellationToken = default)
    {
        await dbContext.Proposals.AddAsync(proposal, cancellationToken);
    }

    public async Task<IReadOnlyList<AgentAuditEntry>> GetAuditEntriesAsync(
        string organizationId,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var list = await dbContext.AuditEntries
            .Where(a => a.OrganizationId == organizationId)
            .ToListAsync(cancellationToken);

        return list.OrderByDescending(a => a.TimestampUtc).Take(limit).ToList();
    }

    public async Task AddAuditEntryAsync(AgentAuditEntry entry, CancellationToken cancellationToken = default)
    {
        await dbContext.AuditEntries.AddAsync(entry, cancellationToken);
    }

    public async Task<ToolGovernancePolicy> GetPolicyAsync(string organizationId, CancellationToken cancellationToken = default)
    {
        var policy = await dbContext.Policies
            .FirstOrDefaultAsync(p => p.OrganizationId == organizationId, cancellationToken);

        if (policy is not null)
        {
            return policy;
        }

        policy = new ToolGovernancePolicy { OrganizationId = organizationId };
        await dbContext.Policies.AddAsync(policy, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return policy;
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        return dbContext.SaveChangesAsync(cancellationToken);
    }
}
