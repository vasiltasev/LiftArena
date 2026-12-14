using LiftArena.Scheduling.Domain;
using LiftArena.Tenancy.Contracts;

namespace LiftArena.Scheduling.Tests;

/// <summary>#125: 3 no-shows in 30 days block booking (gym defaults).</summary>
public class NoShowRulesTests
{
    private static readonly BookingRules Rules = new(7, 30, 12, 2, 3, 3, 30, 7, false);
    private static readonly DateTimeOffset Now = new(2027, 3, 10, 12, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset[] DaysAgo(params int[] days) => [.. days.Select(d => Now.AddDays(-d))];

    [Fact]
    public void Three_in_thirty_days_block() => NoShowRules.Evaluate(DaysAgo(1, 10, 29), Now, Rules, null).ShouldBe((3, true));

    [Fact]
    public void Older_ones_dont_count() => NoShowRules.Evaluate(DaysAgo(1, 10, 31), Now, Rules, null).ShouldBe((2, false));

    [Fact]
    public void No_shows_before_the_last_block_were_already_punished() =>
        NoShowRules.Evaluate(DaysAgo(1, 10, 12, 20), Now, Rules, Now.AddDays(-11)).ShouldBe((2, false));

    [Fact]
    public void A_limit_of_zero_switches_blocking_off() =>
        NoShowRules.Evaluate(DaysAgo(1, 2, 3, 4), Now, Rules with { NoShowLimit = 0 }, null).Block.ShouldBeFalse();
}
