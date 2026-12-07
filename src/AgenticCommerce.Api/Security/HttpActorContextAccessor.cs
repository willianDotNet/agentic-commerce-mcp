using System.Security.Claims;
using AgenticCommerce.Application.Abstractions;

namespace AgenticCommerce.Api.Security;

public sealed class HttpActorContextAccessor(IHttpContextAccessor httpContextAccessor) : IActorContextAccessor
{
    private readonly ActorContextAccessor _asyncLocalFallback = new();
    private static readonly AsyncLocal<ActorContext?> ExplicitScope = new();

    public ActorContext Current
    {
        get
        {
            if (ExplicitScope.Value is not null)
            {
                return ExplicitScope.Value;
            }

            var user = httpContextAccessor.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated == true)
            {
                var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)
                    ?? user.FindFirstValue("sub")
                    ?? "unknown-user";
                var displayName = user.FindFirstValue(ClaimTypes.Name) ?? userId;
                var orgId = user.FindFirstValue("organization_id") ?? "org-atlas";
                var role = user.FindFirstValue(ClaimTypes.Role)
                    ?? user.FindFirstValue("role")
                    ?? CommerceRoles.Viewer;
                var scopes = user.FindAll("scope").Select(c => c.Value).ToList();

                return new ActorContext(userId, displayName, orgId, role, scopes);
            }

            return _asyncLocalFallback.Current;
        }
    }

    public IDisposable BeginScope(ActorContext actor)
    {
        var previous = ExplicitScope.Value;
        ExplicitScope.Value = actor;
        return new RestoreScope(previous);
    }

    private sealed class RestoreScope(ActorContext? previous) : IDisposable
    {
        public void Dispose() => ExplicitScope.Value = previous;
    }
}
