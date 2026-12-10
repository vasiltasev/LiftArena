using LiftArena.Billing.Domain;
using LiftArena.SharedKernel.Domain;

namespace LiftArena.Billing.Tests;

/// <summary>#37: how many semi-personal members a trainer has on a day.</summary>
public sealed class TrainerLoadTests
{
    private static readonly Guid Gym = Guid.CreateVersion7();
    private static readonly Guid Trainer = Guid.CreateVersion7();
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset DayStart = new(2026, 12, 9, 23, 0, 0, TimeSpan.Zero);

    private static Plan Offer(BillingType type = BillingType.Recurring) =>
        Plan.Create(Gym, new PlanDetails(
            "With trainer", null, new Money(300000, "MKD"), type, type == BillingType.Recurring ? BillingInterval.Month : null, type == BillingType.OneTime ? 30 : null,
            LocationAccess.AllLocations, [], 0, 0, Money.Zero("MKD"), [new EntitlementDetails(Guid.CreateVersion7(), AllowanceType.Unlimited, null, null)]));

    private static (MemberPlan, Plan, TrainerAssignment) Bought(Plan offer, DateTimeOffset startsAt)
    {
        var memberPlan = MemberPlan.Start(Gym, Guid.CreateVersion7(), offer, PaymentProviderKind.Manual, startsAt);
        memberPlan.ChooseTrainer(Trainer);
        return (memberPlan, offer, TrainerAssignment.SemiPersonal(memberPlan, Trainer));
    }

    private static int Count(DateTimeOffset dayStart, params (MemberPlan MemberPlan, Plan Plan, TrainerAssignment? Assignment)[] bought) =>
        TrainerLoad.Count(
            bought.Select(b => b.Assignment).OfType<TrainerAssignment>(),
            bought.ToDictionary(b => b.MemberPlan.Id, b => (b.MemberPlan, b.Plan)),
            dayStart, dayStart.AddDays(1), Now).GetValueOrDefault(Trainer);

    [Fact]
    public void Running_plans_count_and_ended_ones_dont()
    {
        var running = Bought(Offer(), Now.AddDays(-3));
        var cancelled = Bought(Offer(), Now.AddDays(-3));
        cancelled.Item1.Cancel(Now.AddDays(-1), null);
        var ranOut = Bought(Offer(BillingType.OneTime), Now.AddDays(-40)); // a 30-day pass that ended
        var ended = Bought(Offer(), Now.AddDays(-3));
        ended.Item3.End(Now.AddDays(-1));

        Count(DayStart, running, cancelled, ranOut, ended).ShouldBe(1);
    }

    [Fact]
    public void On_a_later_day_a_renewing_plan_still_counts_but_one_that_ends_before_doesnt()
    {
        var later = DayStart.AddDays(45); // after this month's period
        var renewing = Bought(Offer(), Now.AddDays(-3));
        var ending = Bought(Offer(), Now.AddDays(-3));
        ending.Item1.CancelAtEndOfPeriod(null);
        var startsLater = Bought(Offer(), DayStart.AddDays(60)); // pre-sold for a day after `later`

        Count(later, renewing, ending, startsLater).ShouldBe(1);
        Count(DayStart.AddDays(60), renewing, startsLater).ShouldBe(2);
    }

    [Fact]
    public void An_old_abandoned_card_checkout_holds_no_place()
    {
        var offer = Offer();
        var paying = MemberPlan.StartByCard(Gym, Guid.CreateVersion7(), offer, Money.Zero("MKD"), Now);
        paying.ChooseTrainer(Trainer);

        Count(DayStart, (paying, offer, null)).ShouldBe(0, "its CreatedAt is long before the 30-minute hold (recent holds: integration tests)");
    }
}
