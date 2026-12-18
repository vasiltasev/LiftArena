using LiftArena.Billing.Domain;
using LiftArena.Billing.Persistence;
using LiftArena.CheckIn.Contracts;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Billing.Features;

internal sealed record MyMemberAssignment(TrainerAssignmentType Type, string? PlanName);

/// <param name="Type">The newest assignment's type (kept for older apps); <paramref name="Assignments"/> has every current one.</param>
/// <param name="InGymSince">Their latest entry when they're in the gym now (counted for AutoCheckoutMinutes); else null.</param>
/// <param name="Assignments">Every current assignment to me, newest first: e.g. semi-personal from a plan and personal training.</param>
internal sealed record MyMemberResponse(
    Guid GymUserId, string FirstName, string LastName, Uri? PhotoUrl, TrainerAssignmentType Type, string? PlanName, DateTimeOffset? InGymSince,
    IReadOnlyList<MyMemberAssignment> Assignments);

/// <summary>
/// A trainer's "My members" (#128, design/screens.md): the members assigned to them now (semi-personal from the plan
/// bought, personal from #129), people in the gym now first, for logging workouts on the floor. Only one's own; a
/// member's plans are shown only while they're assigned to the trainer asking.
/// </summary>
internal static class MyMembersEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/trainers/me/members", ListAsync).WithName("GetMyMembers").WithTags("Memberships")
            .WithSummary("Members assigned to me now, people in the gym first (trainers)").RequirePermission(Permissions.GymRead);

        gym.MapGet("/trainers/me/members/{gymUserId:guid}/plans", PlansAsync).WithName("GetMyMemberPlans").WithTags("Memberships")
            .WithSummary("An assigned member's plans and what's left (their trainer)").RequirePermission(Permissions.GymRead)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Ok<List<MyMemberResponse>>> ListAsync(
        ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, ICheckInApi checkIn, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var assignments = await Current(db, tenant.GymUserId!.Value, now).ToListAsync(cancellationToken);
        var linked = assignments.Where(a => a.MemberPlanId is not null).Select(a => a.MemberPlanId!.Value).ToList();
        var running = (await db.MemberPlans.AsNoTracking().Where(m => linked.Contains(m.Id)).ToListAsync(cancellationToken))
            .Where(m => m.IsRunning(now)).Select(m => m.Id).ToHashSet();
        assignments = [.. assignments.Where(a => a.MemberPlanId is not { } plan || running.Contains(plan))]; // a plan that ran out (not renewed) ends it
        var byMember = assignments.GroupBy(a => a.MemberGymUserId).ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.StartsAt).ToList());
        var latest = byMember.Values.Select(g => g[0]).ToList();
        var planIds = assignments.Where(a => a.MemberPlanId is not null).Select(a => a.MemberPlanId!.Value).ToList();
        var planNames = await (
            from mp in db.MemberPlans.AsNoTracking()
            join p in db.Plans.AsNoTracking() on mp.PlanId equals p.Id
            where planIds.Contains(mp.Id)
            select new { mp.Id, p.Name }).ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
        var ids = latest.Select(a => a.MemberGymUserId).ToList();
        var inGym = await checkIn.GetPeopleInAsync(ids, cancellationToken);
        var people = (await tenancy.GetGymUsersAsync(tenant.GymId!.Value, ids, cancellationToken)).ToDictionary(p => p.Id, p => p.UserId);

        var members = new List<MyMemberResponse>();
        foreach (var a in latest)
        {
            var profile = people.TryGetValue(a.MemberGymUserId, out var userId) ? await identity.GetProfileAsync(userId, cancellationToken) : null;
            members.Add(new MyMemberResponse(
                a.MemberGymUserId, profile?.FirstName ?? "", profile?.LastName ?? "", profile?.PhotoUrl, a.Type,
                a.MemberPlanId is { } plan ? planNames.GetValueOrDefault(plan) : null, inGym.TryGetValue(a.MemberGymUserId, out var since) ? since : null,
                [.. byMember[a.MemberGymUserId].Select(x => new MyMemberAssignment(x.Type, x.MemberPlanId is { } p ? planNames.GetValueOrDefault(p) : null))]));
        }

        return TypedResults.Ok(members
            .OrderBy(m => m.InGymSince is null)
            .ThenByDescending(m => m.InGymSince)
            .ThenBy(m => m.FirstName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(m => m.LastName, StringComparer.CurrentCultureIgnoreCase)
            .ToList());
    }

    private static async Task<Results<Ok<List<MemberPlanResponse>>, ProblemHttpResult>> PlansAsync(
        Guid gymUserId, ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (!await Current(db, tenant.GymUserId!.Value, now).AnyAsync(a => a.MemberGymUserId == gymUserId, cancellationToken))
        {
            return BillingErrors.MemberNotFound.ToProblem(); // not (or no longer) mine: nothing to see
        }

        return TypedResults.Ok(await MemberPlanEndpoints.ForMemberAsync(db, tenancy, identity, tenant.GymId!.Value, gymUserId, now, cancellationToken));
    }

    private static IQueryable<TrainerAssignment> Current(BillingDbContext db, Guid trainer, DateTimeOffset now) =>
        db.TrainerAssignments.AsNoTracking().Where(a => a.TrainerGymUserId == trainer && a.StartsAt <= now && (a.EndsAt == null || a.EndsAt > now));
}
