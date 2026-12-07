using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace LiftArena.Tenancy.Features.TenantResolution;

/// <summary>
/// Endpoint filter on the whole <c>/api/v1/gyms/{gymId}</c> route group: before any tenant endpoint runs, checks that
/// the caller belongs to that gym and fills <see cref="ITenantContext"/> with their roles and locations.
/// A filter (not middleware) because it should run only for tenant routes, after routing has parsed {gymId}.
/// </summary>
internal sealed class TenantResolutionFilter(
    TenancyDbContext db,
    TenantContext tenant,
    ICurrentUser currentUser,
    IMemoryCache cache) : IEndpointFilter
{
    /// <summary>
    /// Roles are looked up per request (not stored in the JWT) and cached briefly: a removed role stops working within
    /// this time, and switching gyms needs no new login.
    /// </summary>
    public static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        if (currentUser.UserId is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        if (!Guid.TryParse(context.HttpContext.GetRouteValue("gymId")?.ToString(), out var gymId))
        {
            return TenancyErrors.GymNotAvailable.ToProblem();
        }

        var access = await FindAccessAsync(gymId, userId, context.HttpContext.RequestAborted);
        if (access is null)
        {
            tenant.Clear();
            return TenancyErrors.GymNotAvailable.ToProblem(); // 404, never 403: don't reveal the gym exists
        }

        tenant.Resolve(gymId, access.GymUserId, access.Roles, access.LocationIds);
        return await next(context);
    }

    private async Task<GymAccess?> FindAccessAsync(Guid gymId, Guid userId, CancellationToken cancellationToken)
    {
        var key = $"tenancy:access:{gymId}:{userId}";
        if (cache.TryGetValue(key, out GymAccess? cached))
        {
            return cached;
        }

        // Select the gym first: the lookup itself runs under the query filter and row-level security.
        tenant.SelectGym(gymId);
        var access = await db.GymUsers
            .Where(g => g.GymId == gymId && g.UserId == userId && g.Status != GymUserStatus.Left)
            .Select(g => new GymAccess(
                g.Id,
                g.Roles.Select(r => r.Role).ToList(),
                g.Locations.Select(l => l.LocationId).ToList()))
            .FirstOrDefaultAsync(cancellationToken);

        // Only successes are cached, so someone who just joined isn't refused for the next 30 seconds.
        if (access is not null)
        {
            cache.Set(key, access, CacheDuration);
        }

        return access;
    }

    private sealed record GymAccess(Guid GymUserId, List<GymRole> Roles, List<Guid> LocationIds);
}
