namespace AgenticCommerce.Application.Abstractions;

public static class CommerceRoles
{
    public const string CatalogManager = "CatalogManager";
    public const string StoreOperator = "StoreOperator";
    public const string Viewer = "Viewer";
}

public sealed record ActorContext(
    string UserId,
    string DisplayName,
    string OrganizationId,
    string Role,
    IReadOnlyList<string> Scopes)
{
    public static ActorContext SystemDefault { get; } = new(
        "dev-operator",
        "Operador Atlas",
        "org-atlas",
        CommerceRoles.StoreOperator,
        ["catalog:read", "proposals:create"]);

    public bool CanApproveProposals =>
        string.Equals(Role, CommerceRoles.CatalogManager, StringComparison.OrdinalIgnoreCase);

    public bool CanCreateProposals =>
        string.Equals(Role, CommerceRoles.CatalogManager, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Role, CommerceRoles.StoreOperator, StringComparison.OrdinalIgnoreCase);
}

public interface IActorContextAccessor
{
    ActorContext Current { get; }
    IDisposable BeginScope(ActorContext actor);
}

public sealed class ActorContextAccessor : IActorContextAccessor
{
    private static readonly AsyncLocal<ActorContext?> ScopeCurrent = new();

    public ActorContext Current => ScopeCurrent.Value ?? ActorContext.SystemDefault;

    public IDisposable BeginScope(ActorContext actor)
    {
        var previous = ScopeCurrent.Value;
        ScopeCurrent.Value = actor;
        return new RestoreScope(previous);
    }

    private sealed class RestoreScope(ActorContext? previous) : IDisposable
    {
        public void Dispose() => ScopeCurrent.Value = previous;
    }
}
