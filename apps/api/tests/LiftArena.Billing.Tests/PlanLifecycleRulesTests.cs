using LiftArena.Billing.Domain;
using LiftArena.SharedKernel.Domain;

namespace LiftArena.Billing.Tests;

/// <summary>#36: when a plan can be cancelled and frozen, without a database.</summary>
public sealed class PlanLifecycleRulesTests
{
    private static readonly Guid Gym = Guid.CreateVersion7();
    private static readonly Guid Access = Guid.CreateVersion7();
    private static readonly TimeZoneInfo Skopje = TimeZoneInfo.FindSystemTimeZoneById("Europe/Skopje");

    // 10:00 in Skopje on 9 December 2026; the plan started on 1 March 2026 (membership years start on 1 March).
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 9);
    private static readonly DateTimeOffset Started = new(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);

    private static Plan Offer(int commitmentMonths = 0, int freezeDays = 30, BillingType type = BillingType.Recurring) =>
        Plan.Create(Gym, new PlanDetails(
            "Monthly", null, new Money(180000, "MKD"), type, type == BillingType.Recurring ? BillingInterval.Month : null, type == BillingType.OneTime ? 30 : null,
            LocationAccess.AllLocations, [], commitmentMonths, freezeDays, Money.Zero("MKD"), [new EntitlementDetails(Access, AllowanceType.Unlimited, null, null)]));

    /// <summary>A plan bought on 1 March (00:00 UTC) and renewed every month since: the current period is 1 Dec – 1 Jan.</summary>
    private static MemberPlan Running(Plan offer)
    {
        var memberPlan = MemberPlan.Start(Gym, Guid.CreateVersion7(), offer, PaymentProviderKind.Manual, Started);
        while (memberPlan.CurrentPeriodEnd <= Now)
        {
            memberPlan.Renew(offer, memberPlan.CurrentPeriodEnd);
        }

        return memberPlan;
    }

    private static (FreezePlan? Plan, Error? Error, string? Field) Check(MemberPlan memberPlan, Plan offer, DateOnly from, DateOnly to, params MembershipFreeze[] history) =>
        FreezeRules.Check(memberPlan, offer, history, from, to, Now, Skopje);

    [Fact]
    public void Cancelling_waits_for_the_commitment_unless_overridden()
    {
        var offer = Offer(commitmentMonths: 12);
        var memberPlan = Running(offer); // commitment until 1 March 2027, period ends 1 January

        memberPlan.CheckCancel(offer, Now).ShouldBe(BillingErrors.CommitmentNotOver);

        memberPlan.OverrideCommitment(Guid.CreateVersion7(), "Moving abroad", Now);
        memberPlan.CheckCancel(offer, Now).ShouldBeNull();
    }

    [Fact]
    public void The_last_period_of_the_commitment_can_be_cancelled()
    {
        var offer = Offer(commitmentMonths: 10); // ends 1 January = the end of the current period
        Running(offer).CheckCancel(offer, Now).ShouldBeNull();
    }

    [Fact]
    public void Passes_and_ended_plans_cant_be_cancelled()
    {
        var pass = Offer(type: BillingType.OneTime);
        MemberPlan.Start(Gym, Guid.CreateVersion7(), pass, PaymentProviderKind.Manual, Now.AddDays(-1)).CheckCancel(pass, Now).ShouldBe(BillingErrors.CantCancel);

        var offer = Offer();
        var ended = Running(offer);
        ended.Cancel(Now, null);
        ended.CheckCancel(offer, Now).ShouldBe(BillingErrors.CantCancel);
    }

    [Fact]
    public void A_freeze_moves_the_end_of_the_period_and_makes_the_plan_frozen_only_on_those_days()
    {
        var offer = Offer();
        var memberPlan = Running(offer);
        var end = memberPlan.CurrentPeriodEnd;

        var (freeze, error, field) = Check(memberPlan, offer, Today.AddDays(1), Today.AddDays(10));
        (error, field).ShouldBe((null, null));
        freeze!.Days.ShouldBe(10);
        freeze.From.ShouldBe(new DateTimeOffset(2026, 12, 9, 23, 0, 0, TimeSpan.Zero), "local midnight of the 10th");

        memberPlan.Freeze(freeze.From, freeze.Until, freeze.Days);
        memberPlan.CurrentPeriodEnd.ShouldBe(end.AddDays(10));
        memberPlan.EffectiveStatus(Now).ShouldBe(MemberPlanStatus.Active);
        memberPlan.EffectiveStatus(Now.AddDays(2)).ShouldBe(MemberPlanStatus.Frozen);
        memberPlan.EffectiveStatus(freeze.Until).ShouldBe(MemberPlanStatus.Active);

        Check(memberPlan, offer, Today.AddDays(12), Today.AddDays(13)).Error.ShouldBe(BillingErrors.FreezeExists, "one freeze at a time");
    }

    [Fact]
    public void Freeze_days_are_limited_per_membership_year()
    {
        var offer = Offer(freezeDays: 30);
        var memberPlan = Running(offer);
        var earlier = MembershipFreeze.Create(Gym, memberPlan.Id, new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 25), null, Guid.CreateVersion7()); // 25 days
        var lastYear = MembershipFreeze.Create(Gym, memberPlan.Id, new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 20), null, Guid.CreateVersion7()); // before the plan's year

        FreezeRules.DaysLeft(memberPlan, offer, [earlier, lastYear], Now, Skopje).ShouldBe(5);
        Check(memberPlan, offer, Today, Today.AddDays(5), earlier).Error.ShouldBe(BillingErrors.FreezeLimit);
        Check(memberPlan, offer, Today, Today.AddDays(4), earlier).Plan!.Days.ShouldBe(5);
    }

    [Fact]
    public void A_plan_bought_today_counts_a_freeze_from_today_in_its_first_year()
    {
        var offer = Offer(freezeDays: 30);
        var memberPlan = MemberPlan.Start(Gym, Guid.CreateVersion7(), offer, PaymentProviderKind.Manual, Now); // bought at 10:00 local
        var (freeze, _, _) = Check(memberPlan, offer, Today, Today.AddDays(9));
        var saved = MembershipFreeze.Create(Gym, memberPlan.Id, Today, Today.AddDays(9), null, Guid.CreateVersion7());

        freeze!.From.ShouldBeLessThan(memberPlan.StartedAt, "local midnight is before the moment it was bought");
        FreezeRules.DaysLeft(memberPlan, offer, [saved], Now, Skopje).ShouldBe(20);
        Check(memberPlan, offer, Today.AddDays(-1), Today).Field.ShouldBe("startsOn");
    }

    [Fact]
    public void A_freeze_starts_today_or_later_inside_the_paid_period()
    {
        var offer = Offer();
        var memberPlan = Running(offer); // paid until 1 January 00:00 UTC (01:00 in Skopje)

        Check(memberPlan, offer, Today.AddDays(-1), Today.AddDays(2)).Field.ShouldBe("startsOn");
        Check(memberPlan, offer, new DateOnly(2027, 1, 2), new DateOnly(2027, 1, 5)).Field.ShouldBe("startsOn");
        Check(memberPlan, offer, Today.AddDays(3), Today.AddDays(2)).Field.ShouldBe("endsOn");
    }

    [Fact]
    public void Overdue_ending_and_no_freeze_offers_cant_be_frozen()
    {
        var offer = Offer();
        var overdue = Running(offer);
        overdue.MarkPastDue(Now.AddDays(-1), "Monthly");
        Check(overdue, offer, Today, Today).Error.ShouldBe(BillingErrors.CantFreeze);

        var ending = Running(offer);
        ending.CancelAtEndOfPeriod(null);
        Check(ending, offer, Today, Today).Error.ShouldBe(BillingErrors.CantFreeze);

        var noFreezes = Offer(freezeDays: 0);
        Check(Running(noFreezes), noFreezes, Today, Today).Error.ShouldBe(BillingErrors.CantFreeze);
    }

    [Fact]
    public void Ending_a_freeze_early_gives_back_the_unused_days()
    {
        var offer = Offer();
        var memberPlan = Running(offer);
        var end = memberPlan.CurrentPeriodEnd;
        memberPlan.Freeze(Now.AddDays(-2), Now.AddDays(8), 10);

        memberPlan.EndFreeze(Now, 8);

        memberPlan.CurrentPeriodEnd.ShouldBe(end.AddDays(2));
        memberPlan.EffectiveStatus(Now).ShouldBe(MemberPlanStatus.Active);
        memberPlan.EffectiveStatus(Now.AddMinutes(-1)).ShouldBe(MemberPlanStatus.Frozen);
    }

    [Fact]
    public void Renewing_at_the_desk_undoes_a_cancellation()
    {
        var offer = Offer();
        var memberPlan = Running(offer);
        memberPlan.CancelAtEndOfPeriod("Too expensive");

        memberPlan.Renew(offer, Now);

        memberPlan.CancelAtPeriodEnd.ShouldBeFalse();
        memberPlan.CancellationReason.ShouldBeNull();
    }
}
