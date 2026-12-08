using System.Security.Claims;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Persistence;

namespace LiftArena.Host.Platform;

public static class Authentication
{
    /// <summary>
    /// Authorization and "who is calling". The authentication scheme itself (JWT bearer) is registered by the Identity
    /// module, which issues the tokens. Integration tests add a test scheme on top.
    /// </summary>
    public static IServiceCollection AddAuthenticationPlatform(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            .AddPolicy(AuthorizationPolicies.PlatformAdmin, policy => policy
                .RequireAuthenticatedUser()
                .RequireClaim(AuthorizationPolicies.PlatformAdminClaim, "true"));

        // Who is calling, for audit columns and tenant resolution. Registered before modules, so it wins over their
        // "nobody" default.
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();
        return services;
    }
}

/// <summary>The user ID from the authenticated principal's "sub" claim (the JWT subject from #19).</summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid? UserId
    {
        get
        {
            var user = accessor.HttpContext?.User;
            var id = user?.FindFirstValue("sub") ?? user?.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(id, out var userId) ? userId : null;
        }
    }
}
