using LiftArena.Billing.Contracts;

namespace LiftArena.Billing.Domain;

/// <summary>A member's plan with its offer and its ledger entries for one service: everything a decision needs.</summary>
internal sealed record PlanForUsage(MemberPlan MemberPlan, Plan Plan, IReadOnlyList<EntitlementUsage> Usages);

/// <param name="Used">Uses in the current period (per period) or overall (in total); 0 for unlimited.</param>
/// <param name="Remaining">Null = unlimited.</param>
/// <param name="PeriodEndsAt">When a per-period allowance resets; null otherwise.</param>
internal sealed record Allowance(AllowanceType Type, int? Quantity, AllowancePeriod? Period, int Used, int? Remaining, DateTimeOffset? PeriodEndsAt);

/// <summary>
/// CanUse as a pure function (ADR 0003, decisions in #32), so every rule is unit-tested without a database:
/// <list type="bullet">
/// <item>Plans that include the service and have started are candidates; a plan whose period ran out counts as expired.</item>
/// <item>Active plans are usable; past-due ones during the gym's grace period; frozen, cancelled, expired ones not.</item>
/// <item>"N per day / week / month" uses calendar periods in the location's time zone (weeks Monday to Sunday).</item>
/// <item>Several usable plans: unlimited first (so limited allowances aren't spent needlessly), then per period, then in
/// total; among equals the one ending soonest.</item>
/// <item>None usable: the most useful reason (payment overdue, frozen, wrong location, used up), or no membership.</item>
/// </list>
/// </summary>
internal static class UsageRules
{
    public static UsageDecision Decide(
        IReadOnlyList<PlanForUsage> plans, Guid serviceId, Guid locationId, DateTimeOffset at, TimeZoneInfo zone, int graceDays)
    {
        ArgumentNullException.ThrowIfNull(plans);
        var denials = new List<UsageDenial>();
        var usable = new List<(PlanForUsage Plan, PlanEntitlement Entitlement, bool Grace)>();

        foreach (var candidate in plans)
        {
            var entitlement = candidate.Plan.Entitlements.FirstOrDefault(e => e.ServiceId == serviceId);
            var status = candidate.MemberPlan.EffectiveStatus(at);
            if (entitlement is null || status is null or MemberPlanStatus.Cancelled or MemberPlanStatus.Expired)
            {
                continue;
            }

            var grace = false;
            if (status == MemberPlanStatus.Frozen)
            {
                denials.Add(UsageDenial.MembershipFrozen);
                continue;
            }

            if (status == MemberPlanStatus.PastDue)
            {
                var since = candidate.MemberPlan.PastDueSince ?? at;
                if (since.AddDays(graceDays) <= at)
                {
                    denials.Add(UsageDenial.PaymentOverdue);
                    continue;
                }

                grace = true;
            }

            if (candidate.Plan.LocationAccess == LocationAccess.SelectedLocations && candidate.Plan.Locations.All(l => l.LocationId != locationId))
            {
                denials.Add(UsageDenial.NotValidAtThisLocation);
                continue;
            }

            if (AllowanceOf(entitlement, candidate.Usages, at, zone).Remaining is <= 0)
            {
                denials.Add(UsageDenial.AllowanceUsedUp);
                continue;
            }

            usable.Add((candidate, entitlement, grace));
        }

        if (usable.Count > 0)
        {
            var best = usable
                .OrderBy(u => u.Entitlement.AllowanceType switch { AllowanceType.Unlimited => 0, AllowanceType.PerPeriod => 1, _ => 2 })
                .ThenBy(u => u.Plan.MemberPlan.CurrentPeriodEnd)
                .First();
            return UsageDecision.Allow(best.Plan.MemberPlan.Id, best.Grace);
        }

        // The reason the desk can do most about comes first.
        UsageDenial[] precedence = [UsageDenial.PaymentOverdue, UsageDenial.MembershipFrozen, UsageDenial.NotValidAtThisLocation, UsageDenial.AllowanceUsedUp];
        return UsageDecision.Deny(precedence.FirstOrDefault(denials.Contains, UsageDenial.NoActiveMembership));
    }

    /// <summary>How much of one entitlement is used and left at <paramref name="at"/>.</summary>
    public static Allowance AllowanceOf(PlanEntitlement entitlement, IEnumerable<EntitlementUsage> usages, DateTimeOffset at, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(entitlement);
        var forService = usages.Where(u => u.ServiceId == entitlement.ServiceId).ToList();
        switch (entitlement.AllowanceType)
        {
            case AllowanceType.Unlimited:
                return new Allowance(AllowanceType.Unlimited, null, null, 0, null, null);
            case AllowanceType.Total:
            {
                var used = -forService.Sum(u => u.Delta);
                return new Allowance(AllowanceType.Total, entitlement.Quantity, null, used, Math.Max(0, (entitlement.Quantity ?? 0) - used), null);
            }

            default:
            {
                var (start, end) = CalendarPeriod(entitlement.Period ?? AllowancePeriod.Month, at, zone);
                var used = -forService.Where(u => u.OccurredAt >= start && u.OccurredAt < end).Sum(u => u.Delta);
                return new Allowance(AllowanceType.PerPeriod, entitlement.Quantity, entitlement.Period, used, Math.Max(0, (entitlement.Quantity ?? 0) - used), end);
            }
        }
    }

    /// <summary>The calendar day, week (Monday to Sunday) or month around <paramref name="at"/> in the location's zone, as UTC instants.</summary>
    public static (DateTimeOffset Start, DateTimeOffset End) CalendarPeriod(AllowancePeriod period, DateTimeOffset at, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);
        var (first, next) = period switch
        {
            AllowancePeriod.Day => (local, local.AddDays(1)),
            AllowancePeriod.Week => (local.AddDays(-(((int)local.DayOfWeek + 6) % 7)), local.AddDays(7 - (((int)local.DayOfWeek + 6) % 7))),
            _ => (new DateOnly(local.Year, local.Month, 1), new DateOnly(local.Year, local.Month, 1).AddMonths(1)),
        };
        return (StartOfDay(first, zone), StartOfDay(next, zone));
    }

    /// <summary>Local midnight as an instant; correct across daylight-saving changes because the offset is looked up per date.</summary>
    private static DateTimeOffset StartOfDay(DateOnly date, TimeZoneInfo zone)
    {
        var midnight = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(midnight, zone.GetUtcOffset(midnight));
    }
}
