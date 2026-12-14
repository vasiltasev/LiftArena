using LiftArena.Billing.Domain;
using LiftArena.Billing.Persistence;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Billing.Features;

/// <param name="Remaining">Null = unlimited.</param>
/// <param name="ResetsAt">When a per-period allowance starts again.</param>
internal sealed record AllowanceResponse(
    Guid ServiceId, string ServiceName, ServiceKind ServiceKind, AllowanceType AllowanceType, int? Quantity, AllowancePeriod? Period,
    int Used, int? Remaining, DateTimeOffset? ResetsAt);

/// <summary>A current or upcoming freeze, in the gym's local dates (both days included).</summary>
internal sealed record FreezeResponse(Guid Id, DateOnly StartsOn, DateOnly EndsOn, int Days);

/// <param name="Status">What the plan is right now (a plan whose period ran out shows Expired at once).</param>
/// <param name="CommitmentOverridden">An Owner or Manager let the member cancel before the commitment ends.</param>
/// <param name="FreezeDaysLeft">Freeze days still allowed in the current membership year.</param>
/// <param name="Freeze">The current or upcoming freeze, if any.</param>
/// <param name="PaidByCard">A card subscription: cancel and freeze change Stripe too, and the card can be replaced.</param>
internal sealed record MemberPlanResponse(
    Guid Id, Guid GymUserId, Guid PlanId, string PlanName, BillingType BillingType, BillingInterval? Interval, Money Price, MemberPlanStatus Status,
    PaymentProviderKind Provider, DateTimeOffset StartedAt, DateTimeOffset CurrentPeriodStart, DateTimeOffset CurrentPeriodEnd,
    DateTimeOffset? CommitmentEndsAt, bool CancelAtPeriodEnd, IReadOnlyList<AllowanceResponse> Allowances,
    string? CancellationReason, bool CommitmentOverridden, int MaxFreezeDaysPerYear, int FreezeDaysLeft, FreezeResponse? Freeze,
    DateTimeOffset? PastDueSince, bool PaidByCard, Guid? TrainerGymUserId, string? TrainerName, Guid? NextTrainerGymUserId = null,
    string? NextTrainerName = null, DateTimeOffset? TrainerChangesAt = null);

/// <summary>
/// A member's plans and what's left of them (#32): the member's own (GET /me/plans, in the gym), and one plan for its
/// owner or the desk. Per-period allowances are counted in the gym's time zone here (a member's overview); CanUse counts
/// in the location's.
/// </summary>
internal static class MemberPlanEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/me/plans", MineAsync).WithName("GetMyPlans").WithTags("Memberships")
            .WithSummary("My plans at this gym, newest first, with what's left of each service").RequirePermission(Permissions.OwnPlansRead);

        gym.MapGet("/member-plans/{id:guid}", GetAsync).WithName("GetMemberPlan").WithTags("Memberships")
            .WithSummary("One plan with its allowances (its owner, or desk staff)").RequirePermission(Permissions.OwnPlansRead)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Ok<List<MemberPlanResponse>>> MineAsync(
        ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, TimeProvider clock, CancellationToken cancellationToken) =>
        TypedResults.Ok(await ForMemberAsync(db, tenancy, identity, tenant.GymId!.Value, tenant.GymUserId!.Value, clock.GetUtcNow(), cancellationToken));

    private static async Task<Results<Ok<MemberPlanResponse>, ProblemHttpResult>> GetAsync(
        Guid id, ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, TimeProvider clock, CancellationToken cancellationToken)
    {
        var plan = await db.MemberPlans.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id && m.Status != MemberPlanStatus.Incomplete, cancellationToken);

        // Someone else's plan looks exactly like a missing one, unless the caller works at the desk.
        if (plan is null || (plan.GymUserId != tenant.GymUserId && !tenant.HasPermission(Permissions.MembersRead)))
        {
            return BillingErrors.MemberPlanNotFound.ToProblem();
        }

        var all = await ForMemberAsync(db, tenancy, identity, tenant.GymId!.Value, plan.GymUserId, clock.GetUtcNow(), cancellationToken);
        return TypedResults.Ok(all.Single(p => p.Id == id));
    }

    /// <summary>All plans of one member with their allowances now (also used by the desk's member detail).</summary>
    internal static async Task<List<MemberPlanResponse>> ForMemberAsync(
        BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, Guid gymId, Guid gymUserId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // Card purchases still waiting for Stripe (Incomplete) aren't plans yet: not listed.
        var memberPlans = await db.MemberPlans.AsNoTracking()
            .Where(m => m.GymUserId == gymUserId && m.Status != MemberPlanStatus.Incomplete)
            .OrderByDescending(m => m.StartedAt).ToListAsync(cancellationToken);
        var planIds = memberPlans.Select(m => m.PlanId).Distinct().ToList();
        var offers = await db.Plans.AsNoTracking().Include(p => p.Entitlements).Where(p => planIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken);
        var services = await db.Services.AsNoTracking().ToDictionaryAsync(s => s.Id, cancellationToken);
        var ids = memberPlans.Select(m => m.Id).ToList();
        var usages = await db.Usages.AsNoTracking().Where(u => ids.Contains(u.MemberPlanId)).ToListAsync(cancellationToken);
        var freezes = await db.Freezes.AsNoTracking().Where(f => ids.Contains(f.MemberPlanId)).ToListAsync(cancellationToken);
        // Semi-personal trainers come from the assignments (#130): the running one, and a planned change from the renewal.
        var assignments = await db.TrainerAssignments.AsNoTracking()
            .Where(a => a.MemberPlanId != null && ids.Contains(a.MemberPlanId.Value) && a.Type == TrainerAssignmentType.SemiPersonal && (a.EndsAt == null || a.EndsAt > now))
            .ToListAsync(cancellationToken);
        Guid? CurrentTrainer(MemberPlan m) =>
            assignments.Where(a => a.MemberPlanId == m.Id && a.StartsAt <= now).MaxBy(a => a.StartsAt)?.TrainerGymUserId ?? m.TrainerGymUserId;
        TrainerAssignment? Next(MemberPlan m) => assignments.Where(a => a.MemberPlanId == m.Id && a.StartsAt > now).MinBy(a => a.StartsAt);
        var trainerNames = await TrainerNamesAsync(tenancy, identity, gymId,
            [.. memberPlans.Select(CurrentTrainer).OfType<Guid>(), .. assignments.Select(a => a.TrainerGymUserId)], cancellationToken);
        var zone = TimeZoneInfo.FindSystemTimeZoneById((await tenancy.GetGymByIdAsync(gymId, cancellationToken))?.DefaultTimeZone ?? "Europe/Skopje");

        return [.. memberPlans.Select(m =>
        {
            var offer = offers[m.PlanId];
            var allowances = offer.Entitlements.Select(e =>
            {
                var a = UsageRules.AllowanceOf(e, usages.Where(u => u.MemberPlanId == m.Id), now, zone);
                var service = services.GetValueOrDefault(e.ServiceId);
                return new AllowanceResponse(e.ServiceId, service?.Name ?? "", service?.Kind ?? ServiceKind.Access, a.Type, a.Quantity, a.Period, a.Used, a.Remaining, a.PeriodEndsAt);
            }).OrderBy(a => a.ServiceKind).ThenBy(a => a.ServiceName).ToList();
            var freeze = freezes.Where(f => f.MemberPlanId == m.Id && GymTime.LocalMidnight(f.EndsOn.AddDays(1), zone) > now).MaxBy(f => f.StartsOn);
            return new MemberPlanResponse(
                m.Id, m.GymUserId, m.PlanId, offer.Name, offer.BillingType, offer.Interval, m.Price, m.EffectiveStatus(now) ?? m.Status, m.Provider,
                m.StartedAt, m.CurrentPeriodStart, m.CurrentPeriodEnd, m.CommitmentEndsAt, m.CancelAtPeriodEnd, allowances,
                m.CancellationReason, m.CommitmentOverriddenAt is not null, offer.MaxFreezeDaysPerYear, FreezeRules.DaysLeft(m, offer, freezes, now, zone),
                freeze is null ? null : new FreezeResponse(freeze.Id, freeze.StartsOn, freeze.EndsOn, freeze.Days), m.PastDueSince, m.StripeSubscriptionRef is not null,
                CurrentTrainer(m), CurrentTrainer(m) is { } t ? trainerNames.GetValueOrDefault(t) : null,
                Next(m)?.TrainerGymUserId, Next(m) is { } n ? trainerNames.GetValueOrDefault(n.TrainerGymUserId) : null, Next(m)?.StartsAt);
        })];
    }

    private static async Task<Dictionary<Guid, string>> TrainerNamesAsync(
        ITenancyApi tenancy, IIdentityApi identity, Guid gymId, IReadOnlyCollection<Guid> trainerIds, CancellationToken cancellationToken)
    {
        if (trainerIds.Count == 0)
        {
            return [];
        }

        var people = await tenancy.GetGymUsersAsync(gymId, [.. trainerIds.Distinct()], cancellationToken);
        var contacts = (await identity.GetContactsAsync([.. people.Select(p => p.UserId)], cancellationToken)).ToDictionary(c => c.UserId);
        return people.Where(p => contacts.ContainsKey(p.UserId)).ToDictionary(p => p.Id, p => $"{contacts[p.UserId].FirstName} {contacts[p.UserId].LastName}");
    }
}
