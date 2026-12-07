using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using AgenticCommerce.Application.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace AgenticCommerce.Infrastructure.Security;

public sealed record DevPersona(
    string PersonaId,
    string UserId,
    string DisplayName,
    string OrganizationId,
    string OrganizationName,
    string Role,
    IReadOnlyList<string> Scopes);

public sealed class JwtTokenService(IConfiguration configuration)
{
    public const string DefaultSigningKey = "agentic-commerce-mcp-dev-signing-key-minimum-32-chars-2026!";

    public static IReadOnlyList<DevPersona> BuiltInPersonas { get; } =
    [
        new DevPersona(
            "atlas-manager",
            "ana.silva",
            "Ana Silva (Catalog Manager)",
            "org-atlas",
            "Operações Varejo Atlas",
            CommerceRoles.CatalogManager,
            ["catalog:read", "proposals:create", "proposals:approve", "audit:read"]),
        new DevPersona(
            "atlas-operator",
            "lucas.ferreira",
            "Lucas Ferreira (Store Operator)",
            "org-atlas",
            "Operações Varejo Atlas",
            CommerceRoles.StoreOperator,
            ["catalog:read", "proposals:create"]),
        new DevPersona(
            "atlas-viewer",
            "marina.costa",
            "Marina Costa (Viewer)",
            "org-atlas",
            "Operações Varejo Atlas",
            CommerceRoles.Viewer,
            ["catalog:read"]),
        new DevPersona(
            "boreal-manager",
            "carlos.mendes",
            "Carlos Mendes (Catalog Manager - Boreal)",
            "org-boreal",
            "Loja Boreal",
            CommerceRoles.CatalogManager,
            ["catalog:read", "proposals:create", "proposals:approve", "audit:read"])
    ];

    public string SigningKey =>
        configuration["Jwt:SigningKey"] ?? Environment.GetEnvironmentVariable("JWT_SIGNING_KEY") ?? DefaultSigningKey;

    public string Issuer => configuration["Jwt:Issuer"] ?? "agentic-commerce-mcp";
    public string Audience => configuration["Jwt:Audience"] ?? "agentic-commerce-console";

    public (string Token, DevPersona Persona) IssueTokenForPersona(string personaId)
    {
        var persona = BuiltInPersonas.FirstOrDefault(p =>
            string.Equals(p.PersonaId, personaId, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown dev persona '{personaId}'.", nameof(personaId));

        var token = GenerateToken(persona);
        return (token, persona);
    }

    public string GenerateToken(DevPersona persona)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, persona.UserId),
            new(ClaimTypes.NameIdentifier, persona.UserId),
            new(ClaimTypes.Name, persona.DisplayName),
            new("organization_id", persona.OrganizationId),
            new(ClaimTypes.Role, persona.Role),
            new("role", persona.Role)
        };

        foreach (var scope in persona.Scopes)
        {
            claims.Add(new Claim("scope", scope));
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddHours(8),
            Issuer = Issuer,
            Audience = Audience,
            SigningCredentials = creds
        };

        var handler = new JwtSecurityTokenHandler();
        return handler.WriteToken(handler.CreateToken(descriptor));
    }
}
