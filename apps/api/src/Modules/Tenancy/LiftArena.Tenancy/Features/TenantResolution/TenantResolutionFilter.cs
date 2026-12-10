using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Tenancy.Features.TenantResolution;

/// <summary>
/// Endpoint filter on the whole <c>/api/v1/gyms/{gymId}</c> route group: before any tenant endpoint runs, checks that
/// the caller belongs to that gym and fills <see cref="ITenantContext"/> with their roles and locations.
/// A filter (not middleware) because it should run only for tenant routes, after routing has parsed {gymId}.
/// Also enforces two gym-wide rules (#77): only <c>Active</c> people get in, and a gym that is suspended, cancelled
/// or past its trial is read-only.
/// </summary>
internal sealed class TenantResolutionFilter(
    TenancyDbContext db,
    TenantContext tenant,
    ICurrentUser currentUser,
    TenantAccessCache cache,
    TimeProvider clock) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        if (currentUser.UserId is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var http = context.HttpContext;
        if (!Guid.TryParse(http.GetRouteValue("gymId")?.ToString(), out var gymId))
        {
            return TenancyErrors.GymNotAvailable.ToProblem();
        }

        var access = await FindAccessAsync(gymId, userId, http.RequestAborted);
        if (access is null)
        {
            tenant.Clear();
            return TenancyErrors.GymNotAvailable.ToProblem(); // 404, never 403: don't reveal the gym exists
        }

        // Only active people get in. A suspended person learns why (403 with its own code) instead of "not found":
        // they already know the gym exists, and the app can tell them to contact it.
        if (access.MembershipStatus != GymUserStatus.Active)
        {
            tenant.Clear();
            return TenancyErrors.MembershipSuspended.ToProblem();
        }

        var readOnly = !Gym.IsOperating(access.GymStatus, access.TrialEndsAt, access.PaidUntil, clock.GetUtcNow());
        if (readOnly && IsChange(http.Request.Method) && http.GetEndpoint()?.Metadata.GetMetadata<AllowWhenGymReadOnly>() is null)
        {
            tenant.Clear();
            return TenancyErrors.GymReadOnly.ToProblem();
        }

        tenant.Resolve(gymId, access.GymUserId, access.Roles, access.LocationIds, readOnly);
        return await next(context);
    }

    private static bool IsChange(string method) =>
        !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method));

    private async Task<GymAccess?> FindAccessAsync(Guid gymId, Guid userId, CancellationToken cancellationToken)
    {
        if (cache.TryGet(gymId, userId, out var cached))
        {
            return cached;
        }

        // Select the gym first: the lookup itself runs under the query filter and row-level security.
        tenant.SelectGym(gymId);
        var access = await db.GymUsers
            .Where(g => g.GymId == gymId && g.UserId == userId && g.Status != GymUserStatus.Left)
            .Join(db.Gyms, g => g.GymId, gym => gym.Id, (g, gym) => new GymAccess(
                g.Id,
                g.Status,
                g.Roles.Select(r => r.Role).ToList(),
                g.Locations.Select(l => l.LocationId).ToList(),
                gym.Status,
                gym.TrialEndsAt,
                gym.PaidUntil))
            .FirstOrDefaultAsync(cancellationToken);

        // Only found rows are cached, so someone who just joined isn't refused for the next 30 seconds. Changes made
        // through Tenancy invalidate the gym's entries at once (TenantAccessCache).
        if (access is not null)
        {
            cache.Set(gymId, userId, access);
        }

        return access;
    }
}
