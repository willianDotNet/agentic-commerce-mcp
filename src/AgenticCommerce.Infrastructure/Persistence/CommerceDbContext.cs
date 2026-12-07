using System.Text.Json;
using AgenticCommerce.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace AgenticCommerce.Infrastructure.Persistence;

public sealed class CommerceDbContext(DbContextOptions<CommerceDbContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ActionProposal> Proposals => Set<ActionProposal>();
    public DbSet<AgentAuditEntry> AuditEntries => Set<AgentAuditEntry>();
    public DbSet<ToolGovernancePolicy> Policies => Set<ToolGovernancePolicy>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var listComparer = new ValueComparer<List<string>>(
            (a, b) => a != null && b != null && a.SequenceEqual(b),
            c => c.Aggregate(0, (h, v) => HashCode.Combine(h, v.GetHashCode())),
            c => c.ToList());

        modelBuilder.Entity<Product>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OrganizationId).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Sku).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Category).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Price).HasPrecision(18, 2);
            entity.HasIndex(x => new { x.OrganizationId, x.Sku }).IsUnique();
        });

        modelBuilder.Entity<ActionProposal>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OrganizationId).HasMaxLength(64).IsRequired();
            entity.Property(x => x.TargetSku).HasMaxLength(64);
            entity.Property(x => x.Summary).HasMaxLength(400).IsRequired();
            entity.Property(x => x.CurrentPrice).HasPrecision(18, 2);
            entity.Property(x => x.ProposedPrice).HasPrecision(18, 2);
            entity.HasIndex(x => new { x.OrganizationId, x.Status });
        });

        modelBuilder.Entity<AgentAuditEntry>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OrganizationId).HasMaxLength(64).IsRequired();
            entity.Property(x => x.EventType).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => new { x.OrganizationId, x.TimestampUtc });
        });

        modelBuilder.Entity<ToolGovernancePolicy>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OrganizationId).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => x.OrganizationId).IsUnique();
            entity.Property(x => x.MaxPriceDeltaPercent).HasPrecision(8, 2);

            entity.Property(x => x.AllowedTools)
                .HasConversion(
                    v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                    v => JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions?)null) ?? new List<string>())
                .Metadata.SetValueComparer(listComparer);

            entity.Property(x => x.BlockedPatterns)
                .HasConversion(
                    v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                    v => JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions?)null) ?? new List<string>())
                .Metadata.SetValueComparer(listComparer);
        });
    }
}
