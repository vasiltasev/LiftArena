using LiftArena.Billing.Contracts;
using LiftArena.Billing.Domain;
using LiftArena.SharedKernel.Domain;

namespace LiftArena.Billing.Tests;

/// <summary>CanUse without a database (#32): every rule of UsageRules, including calendar periods in a real time zone.</summary>
public class UsageRulesTests
{
    private static readonly Guid Gym = Guid.CreateVersion7();
    private static readonly Guid Member = Guid.CreateVersion7();
    private static readonly Guid Access = Guid.CreateVersion7();
    private static readonly Guid Sauna = Guid.CreateVersion7();
    private static readonly Guid Centar = Guid.CreateVersion7();
    private static readonly Guid Aerodrom = Guid.CreateVersion7();
    private static readonly TimeZoneInfo Skopje = TimeZoneInfo.FindSystemTimeZoneById("Europe/Skopje");
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    private static Plan Offer(
        params (Guid Service, AllowanceType Type, int? Quantity, AllowancePeriod? Period)[] entitlements) =>
        OfferAt(LocationAccess.AllLocations, [], entitlements);

    private static Plan OfferAt(LocationAccess access, Guid[] locations, params (Guid Service, AllowanceType Type, int? Quantity, AllowancePeriod? Period)[] entitlements) =>
        Plan.Create(Gym, new PlanDetails(
            "Offer", null, new Money(180000, "MKD"), BillingType.Recurring, BillingInterval.Month, null, access, locations, 0, 0, Money.Zero("MKD"),
            [.. entitlements.Select(e => new EntitlementDetails(e.Service, e.Type, e.Quantity, e.Period))]));

    private static PlanForUsage Bought(Plan offer, DateTimeOffset? startsAt = null, params EntitlementUsage[] usages) =>
        new(MemberPlan.Start(Gym, Member, offer, PaymentProviderKind.Manual, startsAt ?? Now.AddDays(-5)), offer, usages);

    private static EntitlementUsage Used(PlanForUsage plan, Guid service, DateTimeOffset at) =>
        EntitlementUsage.Use(Gym, plan.MemberPlan.Id, service, "CheckIn", Guid.CreateVersion7(), at);

    private static UsageDecision Decide(Guid service, Guid location, DateTimeOffset at, int graceDays, params PlanForUsage[] plans) =>
        UsageRules.Decide(plans, service, location, at, Skopje, graceDays);

    private static UsageDecision Decide(Guid service, params PlanForUsage[] plans) => Decide(service, Centar, Now, 3, plans);

    [Fact]
    public void An_unlimited_plan_lets_the_member_in()
    {
        var plan = Bought(Offer((Access, AllowanceType.Unlimited, null, null)));

        var decision = Decide(Access, plan);

        decision.Allowed.ShouldBeTrue();
        decision.MemberPlanId.ShouldBe(plan.MemberPlan.Id);
    }

    [Fact]
    public void Without_a_plan_that_includes_the_service_there_is_no_membership()
    {
        Decide(Access).Denial.ShouldBe(UsageDenial.NoActiveMembership);
        Decide(Sauna, Bought(Offer((Access, AllowanceType.Unlimited, null, null)))).Denial.ShouldBe(UsageDenial.NoActiveMembership);
    }

    [Fact]
    public void A_plan_counts_only_between_its_start_and_its_end()
    {
        var offer = Offer((Access, AllowanceType.Unlimited, null, null));

        Decide(Access, Bought(offer, startsAt: Now.AddDays(2))).Denial.ShouldBe(UsageDenial.NoActiveMembership, "starts next week");
        Decide(Access, Bought(offer, startsAt: Now.AddMonths(-2))).Denial.ShouldBe(UsageDenial.NoActiveMembership, "its month ran out: expired at once");
    }

    [Fact]
    public void An_overdue_payment_is_tolerated_for_the_grace_period_only()
    {
        var plan = Bought(Offer((Access, AllowanceType.Unlimited, null, null)));
        plan.MemberPlan.MarkPastDue(Now.AddDays(-2), "Monthly");

        var during = Decide(Access, Centar, Now, graceDays: 3, plan);
        during.Allowed.ShouldBeTrue();
        during.InGracePeriod.ShouldBeTrue("the desk sees a warning");

        Decide(Access, Centar, Now.AddDays(1).AddMinutes(1), graceDays: 3, plan).Denial.ShouldBe(UsageDenial.PaymentOverdue);
    }

    [Fact]
    public void A_frozen_plan_cant_be_used()
    {
        var plan = Bought(Offer((Access, AllowanceType.Unlimited, null, null)));
        plan.MemberPlan.Freeze(Now.AddDays(-1), Now.AddDays(5), 6);

        Decide(Access, plan).Denial.ShouldBe(UsageDenial.MembershipFrozen);
    }

    [Fact]
    public void A_plan_for_some_locations_works_only_there()
    {
        var plan = Bought(OfferAt(LocationAccess.SelectedLocations, [Centar], (Access, AllowanceType.Unlimited, null, null)));

        Decide(Access, Centar, Now, 3, plan).Allowed.ShouldBeTrue();
        Decide(Access, Aerodrom, Now, 3, plan).Denial.ShouldBe(UsageDenial.NotValidAtThisLocation);
    }

    [Fact]
    public void A_package_is_used_up_after_its_total_and_a_refund_gives_one_back()
    {
        var offer = Offer((Access, AllowanceType.Total, 2, null));
        var plan = Bought(offer);
        var first = Used(plan, Access, Now.AddDays(-3));
        var second = Used(plan, Access, Now.AddDays(-1));

        Decide(Access, plan with { Usages = [first] }).Allowed.ShouldBeTrue();
        Decide(Access, plan with { Usages = [first, second] }).Denial.ShouldBe(UsageDenial.AllowanceUsedUp);

        var refund = EntitlementUsage.Refund(Gym, plan.MemberPlan.Id, Access, second.ReferenceType, second.ReferenceId, Now);
        Decide(Access, plan with { Usages = [first, second, refund] }).Allowed.ShouldBeTrue();
    }

    [Fact]
    public void Per_month_allowances_reset_on_the_first_in_the_locations_time_zone()
    {
        var plan = Bought(Offer((Sauna, AllowanceType.PerPeriod, 1, AllowancePeriod.Month)), startsAt: new DateTimeOffset(2026, 3, 20, 0, 0, 0, TimeSpan.Zero));

        // 31 March 23:30 in Skopje is 21:30 UTC (summer time, UTC+2): still March.
        var lateMarch = Used(plan, Sauna, new DateTimeOffset(2026, 3, 31, 21, 30, 0, TimeSpan.Zero));
        // 1 April 00:30 in Skopje is 31 March 22:30 UTC: already April.
        var earlyApril = Used(plan, Sauna, new DateTimeOffset(2026, 3, 31, 22, 30, 0, TimeSpan.Zero));
        var aprilNoon = new DateTimeOffset(2026, 4, 1, 10, 0, 0, TimeSpan.Zero);

        Decide(Sauna, Centar, aprilNoon, 3, plan with { Usages = [lateMarch] }).Allowed.ShouldBeTrue("March's visit doesn't count in April");
        Decide(Sauna, Centar, aprilNoon, 3, plan with { Usages = [earlyApril] }).Denial.ShouldBe(UsageDenial.AllowanceUsedUp, "past local midnight it is April");
    }

    [Fact]
    public void Just_after_local_midnight_on_the_first_it_is_already_the_new_month()
    {
        var plan = Bought(Offer((Sauna, AllowanceType.PerPeriod, 1, AllowancePeriod.Month)), startsAt: new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero));
        var midMarch = Used(plan, Sauna, new DateTimeOffset(2026, 3, 15, 10, 0, 0, TimeSpan.Zero));

        // 1 April 00:15 in Skopje: in UTC it is still 31 March, but the member's month (and the gym's) is April.
        var justAfterMidnight = new DateTimeOffset(2026, 3, 31, 22, 15, 0, TimeSpan.Zero);
        Decide(Sauna, Centar, justAfterMidnight, 3, plan with { Usages = [midMarch] }).Allowed.ShouldBeTrue();
    }

    [Fact]
    public void Weeks_run_monday_to_sunday()
    {
        var plan = Bought(Offer((Sauna, AllowanceType.PerPeriod, 1, AllowancePeriod.Week)), startsAt: new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero));
        var sunday = Used(plan, Sauna, new DateTimeOffset(2026, 12, 6, 18, 0, 0, TimeSpan.Zero)); // Sunday 6 Dec
        var monday = new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);

        Decide(Sauna, Centar, monday, 3, plan with { Usages = [sunday] }).Allowed.ShouldBeTrue("a new week began on Monday");
        Decide(Sauna, Centar, monday.AddDays(3), 3, plan with { Usages = [Used(plan, Sauna, monday)] }).Denial.ShouldBe(UsageDenial.AllowanceUsedUp);
    }

    [Fact]
    public void A_day_is_a_local_day_even_when_the_clocks_change()
    {
        // 29 March 2026: Europe springs forward, so that local day lasts 23 hours.
        var (start, end) = UsageRules.CalendarPeriod(AllowancePeriod.Day, new DateTimeOffset(2026, 3, 29, 12, 0, 0, TimeSpan.Zero), Skopje);

        start.ShouldBe(new DateTimeOffset(2026, 3, 28, 23, 0, 0, TimeSpan.Zero));
        end.ShouldBe(new DateTimeOffset(2026, 3, 29, 22, 0, 0, TimeSpan.Zero));
        (end - start).ShouldBe(TimeSpan.FromHours(23));
    }

    [Fact]
    public void Unlimited_plans_are_used_before_limited_ones_and_then_the_one_ending_first()
    {
        var unlimited = Bought(Offer((Access, AllowanceType.Unlimited, null, null)), startsAt: Now.AddDays(-1));
        var perWeek = Bought(Offer((Access, AllowanceType.PerPeriod, 3, AllowancePeriod.Week)), startsAt: Now.AddDays(-20));
        Decide(Access, perWeek, unlimited).MemberPlanId.ShouldBe(unlimited.MemberPlan.Id, "don't spend a limited allowance needlessly");

        var olderPackage = Bought(Offer((Access, AllowanceType.Total, 10, null)), startsAt: Now.AddDays(-25));
        var newerPackage = Bought(Offer((Access, AllowanceType.Total, 10, null)), startsAt: Now.AddDays(-2));
        Decide(Access, newerPackage, olderPackage).MemberPlanId.ShouldBe(olderPackage.MemberPlan.Id, "use what runs out first");
    }

    [Fact]
    public void When_nothing_is_usable_the_most_useful_reason_wins()
    {
        var usedUp = Bought(Offer((Access, AllowanceType.Total, 1, null)));
        usedUp = usedUp with { Usages = [Used(usedUp, Access, Now.AddDays(-1))] };
        var overdue = Bought(Offer((Access, AllowanceType.Unlimited, null, null)));
        overdue.MemberPlan.MarkPastDue(Now.AddDays(-10), "Monthly");

        Decide(Access, usedUp, overdue).Denial.ShouldBe(UsageDenial.PaymentOverdue, "paying fixes it today; the desk can take the payment");
    }
}
