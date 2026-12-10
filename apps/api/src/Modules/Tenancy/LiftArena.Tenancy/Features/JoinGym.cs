using LiftArena.Billing.Contracts;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LiftArena.Tenancy.Features;

internal sealed record JoinGymResponse(Guid GymId, string Slug, string Name, IReadOnlyList<GymRole> Roles);

/// <summary>
/// Joining a gym as a member (#27, flow 3): no purchase needed; the person then shows as "no active membership" at
/// the desk and can buy there or in the app. In the /gyms group, not /gyms/{gymId}: the tenant check would refuse
/// someone who isn't part of the gym yet. The route template is still /gyms/{gymId}/join.
/// </summary>
internal static class JoinGymEndpoint
{
    public static void Map(RouteGroupBuilder gyms) =>
        gyms.MapPost("/{gymId:guid}/join", JoinAsync).WithName("JoinGym").WithSummary("Join this gym as a member (no purchase needed)")
            .ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<Results<Ok<JoinGymResponse>, ProblemHttpResult>> JoinAsync(
        Guid gymId, ICurrentUser currentUser, TenantContext tenant, TenancyDbContext db, IIdentityApi identity, IBillingApi billing, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var gym = await db.Gyms.AsNoTracking().FirstOrDefaultAsync(g => g.Id == gymId, cancellationToken);
        if (gym is null || !gym.IsPubliclyVisible(now))
        {
            return TenancyErrors.GymNotFound.ToProblem();
        }

        var userId = currentUser.UserId!.Value;

        // Members need an emergency contact (CLAUDE.md, Module 1: required for members, optional for staff).
        if (!await identity.HasEmergencyContactAsync(userId, cancellationToken))
        {
            return TenancyErrors.EmergencyContactRequired.ToProblem();
        }

        tenant.SelectGym(gymId); // RLS: write rows of this gym
        var gymUser = await db.GymUsers.Include(g => g.Roles).FirstOrDefaultAsync(g => g.UserId == userId, cancellationToken);
        if (gymUser is null)
        {
            gymUser = GymUser.Join(gymId, userId, now);
            db.GymUsers.Add(gymUser);
        }
        else if (gymUser.Status == GymUserStatus.Suspended)
        {
            return TenancyErrors.MembershipSuspended.ToProblem();
        }

        // A new member (not someone already a member) counts against the gym's LiftArena plan (#38).
        var alreadyMember = gymUser.Status == GymUserStatus.Active && gymUser.HasRole(GymRole.Member);
        if (!alreadyMember && await PlanLimits.CheckMemberAsync(db, billing, gymId, cancellationToken) is { } limit)
        {
            return limit.ToProblem();
        }

        gymUser.Rejoin();
        gymUser.AddRole(GymRole.Member);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Pressed twice at once: the other request created the membership; joining is idempotent anyway.
        }

        return TypedResults.Ok(new JoinGymResponse(gym.Id, gym.Slug, gym.Name, [.. gymUser.Roles.Select(r => r.Role).Order()]));
    }
}
