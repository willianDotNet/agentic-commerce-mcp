using System.Text.Json;
using AgenticCommerce.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgenticCommerce.Infrastructure.Persistence;

public static class CatalogDataSeeder
{
    private sealed record SeedPayload(List<ProductSeed> Products);

    private sealed record ProductSeed(
        string OrganizationId,
        string Sku,
        string Name,
        string Category,
        string? Description,
        decimal? Price,
        int StockQuantity,
        string? Brand,
        string? ImageUrl);

    public static async Task SeedAsync(CommerceDbContext dbContext, string? seedFilePath = null)
    {
        await dbContext.Database.EnsureCreatedAsync();

        if (!await dbContext.Policies.AnyAsync())
        {
            dbContext.Policies.AddRange(
                new ToolGovernancePolicy
                {
                    OrganizationId = "org-atlas",
                    MaxToolCallsPerRun = 5,
                    MaxPriceDeltaPercent = 25m,
                    MaxStockDeltaUnits = 200,
                    AllowDirectWriteExecution = false
                },
                new ToolGovernancePolicy
                {
                    OrganizationId = "org-boreal",
                    MaxToolCallsPerRun = 4,
                    MaxPriceDeltaPercent = 20m,
                    MaxStockDeltaUnits = 100,
                    AllowDirectWriteExecution = false
                });
        }

        if (!await dbContext.Products.AnyAsync())
        {
            var products = LoadProductsFromFileOrFallback(seedFilePath);
            dbContext.Products.AddRange(products);
        }

        if (!await dbContext.Proposals.AnyAsync())
        {
            var hubProduct = await dbContext.Products.FirstOrDefaultAsync(p => p.Sku == "ATL-KEY-001");
            if (hubProduct is null)
            {
                await dbContext.SaveChangesAsync();
                hubProduct = await dbContext.Products.FirstOrDefaultAsync(p => p.Sku == "ATL-KEY-001");
            }

            if (hubProduct is not null)
            {
                var payload = new AdjustPricePayload(hubProduct.Id, hubProduct.Sku, hubProduct.Price, 369.90m, -7.5m);
                dbContext.Proposals.Add(new ActionProposal
                {
                    OrganizationId = "org-atlas",
                    Type = ProposalType.AdjustPrice,
                    Status = ProposalStatus.PendingApproval,
                    TargetProductId = hubProduct.Id,
                    TargetSku = hubProduct.Sku,
                    Summary = "Ajuste de preço ATL-KEY-001: R$ 399,90 -> R$ 369,90 (-7,5%)",
                    Reason = "Campanha semanal de periféricos de escritório Operações Varejo Atlas.",
                    PayloadJson = JsonSerializer.Serialize(payload),
                    CurrentPrice = hubProduct.Price,
                    ProposedPrice = 369.90m,
                    RequestedBy = "lucas.ferreira",
                    RequestedByRole = "StoreOperator",
                    AgentRunId = "seed-run-001"
                });
            }
        }

        if (!await dbContext.AuditEntries.AnyAsync())
        {
            dbContext.AuditEntries.Add(new AgentAuditEntry
            {
                OrganizationId = "org-atlas",
                AgentRunId = "seed-run-001",
                Actor = "system-seeder",
                ActorRole = "System",
                EventType = "CatalogSeeded",
                ActionDetail = "Catálogo inicial Operações Varejo Atlas carregado com itens completos, itens com pendência cadastral e política de governança MCP.",
                Outcome = "Success"
            });
        }

        await dbContext.SaveChangesAsync();
    }

    private static List<Product> LoadProductsFromFileOrFallback(string? seedFilePath)
    {
        var candidatePaths = new[]
        {
            seedFilePath,
            Path.Combine(AppContext.BaseDirectory, "samples", "store-operations-seed.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "samples", "store-operations-seed.json"),
            Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "samples", "store-operations-seed.json"))
        };

        foreach (var path in candidatePaths.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path!);
                var payload = JsonSerializer.Deserialize<SeedPayload>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                if (payload?.Products is { Count: > 0 })
                {
                    return payload.Products.Select(p => new Product
                    {
                        OrganizationId = p.OrganizationId,
                        Sku = p.Sku,
                        Name = p.Name,
                        Category = p.Category,
                        Description = p.Description,
                        Price = p.Price,
                        StockQuantity = p.StockQuantity,
                        Brand = p.Brand,
                        ImageUrl = p.ImageUrl,
                        IsActive = true
                    }).ToList();
                }
            }
        }

        return
        [
            new Product
            {
                OrganizationId = "org-atlas",
                Sku = "ATL-KEY-001",
                Name = "Teclado Mecânico Atlas K80",
                Category = "Eletronicos",
                Description = "Teclado mecânico compacto ABNT2 com switches táteis silenciosos e conexão USB-C.",
                Price = 399.90m,
                StockQuantity = 42,
                Brand = "Atlas Gear",
                ImageUrl = "https://assets.atlas.local/products/atl-key-001.png"
            },
            new Product
            {
                OrganizationId = "org-atlas",
                Sku = "ATL-CAM-002",
                Name = "Webcam Atlas Vision Full HD",
                Category = "Eletronicos",
                Description = null,
                Price = 289.00m,
                StockQuantity = 18,
                Brand = "Atlas Gear",
                ImageUrl = null
            },
            new Product
            {
                OrganizationId = "org-atlas",
                Sku = "ATL-MOU-003",
                Name = "Mouse Ergonômico Atlas Vertical",
                Category = "Eletronicos",
                Description = "Mouse vertical sem fio com sensor óptico de 4000 DPI para jornadas prolongadas.",
                Price = 219.90m,
                StockQuantity = 64,
                Brand = "Atlas Gear",
                ImageUrl = "https://assets.atlas.local/products/atl-mou-003.png"
            },
            new Product
            {
                OrganizationId = "org-atlas",
                Sku = "ATL-MON-004",
                Name = "Suporte Articulado Duplo Atlas",
                Category = "Escritorio",
                Description = null,
                Price = 349.00m,
                StockQuantity = 15,
                Brand = null,
                ImageUrl = "https://assets.atlas.local/products/atl-mon-004.png"
            },
            new Product
            {
                OrganizationId = "org-atlas",
                Sku = "ATL-CHR-005",
                Name = "Cadeira Operacional Atlas Mesh",
                Category = "Escritorio",
                Description = "Cadeira ergonômica com encosto respirável e apoio lombar ajustável.",
                Price = 1190.00m,
                StockQuantity = 9,
                Brand = "Atlas Office",
                ImageUrl = "https://assets.atlas.local/products/atl-chr-005.png"
            },
            new Product
            {
                OrganizationId = "org-atlas",
                Sku = "ATL-HUB-006",
                Name = "Hub USB-C 8 Portas Atlas",
                Category = "Acessorios",
                Description = "Hub multifuncional com HDMI 4K, Ethernet Gigabit e leitor SD.",
                Price = null,
                StockQuantity = 31,
                Brand = "Atlas Gear",
                ImageUrl = null
            },
            new Product
            {
                OrganizationId = "org-atlas",
                Sku = "ATL-BAG-007",
                Name = "Mochila Executiva Atlas 16\"",
                Category = "Acessorios",
                Description = "Mochila resistente à água com compartimento acolchoado para notebook.",
                Price = 279.00m,
                StockQuantity = 27,
                Brand = "Atlas Travel",
                ImageUrl = "https://assets.atlas.local/products/atl-bag-007.png"
            },
            new Product
            {
                OrganizationId = "org-atlas",
                Sku = "ATL-MIC-008",
                Name = "Microfone Condensador Mesa Atlas",
                Category = "Eletronicos",
                Description = null,
                Price = 329.00m,
                StockQuantity = 12,
                Brand = "Atlas Audio",
                ImageUrl = "https://assets.atlas.local/products/atl-mic-008.png"
            },
            new Product
            {
                OrganizationId = "org-boreal",
                Sku = "BOR-TEC-101",
                Name = "Cafeteira Inox Boreal 1.2L",
                Category = "Casa",
                Description = "Cafeteira elétrica programável com jarra térmica dupla.",
                Price = 449.00m,
                StockQuantity = 20,
                Brand = "Boreal Casa",
                ImageUrl = "https://assets.boreal.local/products/bor-tec-101.png"
            },
            new Product
            {
                OrganizationId = "org-boreal",
                Sku = "BOR-CAD-102",
                Name = "Luminária de Chão Boreal Nórdica",
                Category = "Casa",
                Description = null,
                Price = 319.00m,
                StockQuantity = 7,
                Brand = null,
                ImageUrl = null
            }
        ];
    }
}
