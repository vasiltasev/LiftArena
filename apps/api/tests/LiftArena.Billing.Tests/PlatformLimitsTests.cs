using System.Reflection;
using LiftArena.Billing.Domain;
using LiftArena.Billing.Payments;
using LiftArena.Tenancy.Contracts;

namespace LiftArena.Billing.Tests;

/// <summary>#38: which plan's limits apply to a gym.</summary>
public sealed class PlatformLimitsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);
    private static readonly PlatformPlan Starter = Plan(PlatformPlan.Starter);
    private static readonly PlatformPlan Business = Plan(PlatformPlan.Business);
    private static readonly IReadOnlyList<PlatformPlan> Plans = [Starter, Business];

    /// <summary>Plans are seeded by the migration (no public constructor); built here the way EF would.</summary>
    private static PlatformPlan Plan(string code) =>
        (PlatformPlan)typeof(PlatformPlan).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, [typeof(string), typeof(string)])!.Invoke([code, code]);

    private static GymAdminSummary Gym(GymStatus status) => new(Guid.CreateVersion7(), "gym", "Gym", status, null, null, Now.AddMonths(-3));

    [Fact]
    public void A_trial_or_a_gym_without_a_plan_gets_Business_limits()
    {
        PlatformSubscriptions.PlanOf(Plans, Gym(GymStatus.Trial), null, Now).ShouldBe(Business);
        PlatformSubscriptions.PlanOf(Plans, Gym(GymStatus.Active), null, Now).ShouldBe(Business);
    }

    [Fact]
    public void A_bank_transfer_counts_until_its_day_then_no_longer()
    {
        var subscription = GymSubscription.For(Guid.CreateVersion7(), Starter.Id);
        subscription.PaidByTransfer(Starter.Id, PlatformInterval.Month, Now.AddDays(10));

        PlatformSubscriptions.PlanOf(Plans, Gym(GymStatus.Active), subscription, Now).ShouldBe(Starter);
        PlatformSubscriptions.PlanOf(Plans, Gym(GymStatus.Active), subscription, Now.AddDays(11)).ShouldBe(Business);
    }

    [Fact]
    public void A_card_plan_counts_while_active_or_past_due_but_not_once_cancelled()
    {
        var subscription = GymSubscription.For(Guid.CreateVersion7(), Starter.Id);
        subscription.SyncFromStripe(Starter.Id, PlatformInterval.Month, "sub_1", GymSubscriptionStatus.PastDue, Now.AddDays(20), false);
        PlatformSubscriptions.PlanOf(Plans, Gym(GymStatus.PastDue), subscription, Now).ShouldBe(Starter);

        subscription.SyncFromStripe(Starter.Id, PlatformInterval.Month, "sub_1", GymSubscriptionStatus.Cancelled, Now, false);
        PlatformSubscriptions.PlanOf(Plans, Gym(GymStatus.Cancelled), subscription, Now).ShouldBe(Business);
    }
}
