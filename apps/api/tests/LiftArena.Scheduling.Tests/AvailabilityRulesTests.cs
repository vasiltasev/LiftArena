using LiftArena.Scheduling.Domain;

namespace LiftArena.Scheduling.Tests;

/// <summary>#121: a staff member's week of availability is checked as a whole.</summary>
public class AvailabilityRulesTests
{
    private static readonly Guid Centar = Guid.CreateVersion7();
    private static readonly Guid Aerodrom = Guid.CreateVersion7();
    private static readonly Guid[] Works = [Centar, Aerodrom];

    private static AvailabilityInterval At(Guid location, DayOfWeek day, string start, string end, string? from = null, string? until = null) =>
        new(location, day, TimeOnly.Parse(start), TimeOnly.Parse(end), from is null ? null : DateOnly.Parse(from), until is null ? null : DateOnly.Parse(until));

    [Fact]
    public void Morning_and_evening_on_the_same_day_and_other_locations_on_other_days_are_fine()
    {
        AvailabilityRules.Check(
            [At(Centar, DayOfWeek.Monday, "07:00", "12:00"), At(Centar, DayOfWeek.Monday, "16:00", "20:00"), At(Aerodrom, DayOfWeek.Tuesday, "07:00", "12:00")],
            Works).ShouldBeNull();
    }

    [Fact]
    public void Back_to_back_intervals_dont_overlap()
    {
        AvailabilityRules.Check([At(Centar, DayOfWeek.Monday, "07:00", "12:00"), At(Aerodrom, DayOfWeek.Monday, "12:00", "15:00")], Works).ShouldBeNull();
    }

    [Fact]
    public void Nobody_is_at_two_locations_at_once()
    {
        AvailabilityRules.Check([At(Centar, DayOfWeek.Monday, "07:00", "12:00"), At(Aerodrom, DayOfWeek.Monday, "11:00", "15:00")], Works)
            .ShouldBe(SchedulingErrors.AvailabilityOverlap);
    }

    [Fact]
    public void Summer_hours_may_replace_the_usual_ones_when_the_dates_dont_overlap()
    {
        var usual = At(Centar, DayOfWeek.Monday, "07:00", "12:00", until: "2027-06-30");
        var summer = At(Centar, DayOfWeek.Monday, "08:00", "13:00", from: "2027-07-01", until: "2027-08-31");
        AvailabilityRules.Check([usual, summer], Works).ShouldBeNull();

        var open = At(Centar, DayOfWeek.Monday, "08:00", "13:00", from: "2027-06-30");
        AvailabilityRules.Check([usual, open], Works).ShouldBe(SchedulingErrors.AvailabilityOverlap, "30 June is in both");
    }

    [Theory]
    [InlineData("12:00", "07:00")]
    [InlineData("09:00", "09:00")]
    public void An_interval_ends_after_it_starts_on_the_same_day(string start, string end)
    {
        AvailabilityRules.Check([At(Centar, DayOfWeek.Friday, start, end)], Works).ShouldBe(SchedulingErrors.AvailabilityTimeInvalid);
    }

    [Fact]
    public void The_last_day_cant_be_before_the_first()
    {
        AvailabilityRules.Check([At(Centar, DayOfWeek.Friday, "07:00", "09:00", from: "2027-02-01", until: "2027-01-31")], Works)
            .ShouldBe(SchedulingErrors.AvailabilityDatesInvalid);
    }

    [Fact]
    public void Only_at_locations_the_person_works_at()
    {
        AvailabilityRules.Check([At(Guid.CreateVersion7(), DayOfWeek.Friday, "07:00", "09:00")], Works).ShouldBe(SchedulingErrors.AvailabilityLocationInvalid);
    }

    [Fact]
    public void A_week_has_at_most_fifty_intervals()
    {
        var many = Enumerable.Range(0, 51).Select(i => At(Centar, (DayOfWeek)(i % 7), $"{i / 7:00}:00", $"{i / 7:00}:30")).ToList();
        AvailabilityRules.Check(many, Works).ShouldBe(SchedulingErrors.AvailabilityTooMany);
        AvailabilityRules.Check(many.Take(50).ToList(), Works).ShouldBeNull();
    }
}
