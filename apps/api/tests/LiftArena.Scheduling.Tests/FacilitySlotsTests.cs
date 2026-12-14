using LiftArena.Scheduling.Domain;
using LiftArena.Tenancy.Contracts;

namespace LiftArena.Scheduling.Tests;

/// <summary>#127: facility slots = the location's opening hours cut by the slot length, inside the booking window.</summary>
public class FacilitySlotsTests
{
    private static readonly TimeZoneInfo Skopje = TimeZoneInfo.FindSystemTimeZoneById("Europe/Skopje");
    private static readonly BookingRules Rules = new(7, 30, 12, 2, 3, 3, 30, 7, false);
    private static readonly DateOnly Friday = new(2026, 12, 18);
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset Local(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(1));

    private static OpeningHoursDto H(DayOfWeek day, TimeOnly opens, TimeOnly closes) => new(day, opens, closes);

    private static List<DateTimeOffset> Starts(int minutes, params OpeningHoursDto[] hours) =>
        [.. FacilitySlots.OfDay(hours, Friday, minutes, Skopje, Now, Rules).Select(s => s.StartsAt)];

    [Fact]
    public void Opening_hours_are_cut_by_the_slot_length() =>
        Starts(90, H(DayOfWeek.Friday, new TimeOnly(7, 0), new TimeOnly(11, 0))).ShouldBe([Local(18, 7), Local(18, 8, 30)], "a third slot would end after 11:00");

    [Fact]
    public void Hours_past_midnight_run_into_the_next_day() =>
        Starts(60, H(DayOfWeek.Friday, new TimeOnly(22, 0), new TimeOnly(1, 0))).ShouldBe([Local(18, 22), Local(18, 23), Local(19, 0)]);

    [Fact]
    public void Split_days_and_other_days()
    {
        Starts(60, H(DayOfWeek.Friday, new TimeOnly(8, 0), new TimeOnly(9, 0)), H(DayOfWeek.Friday, new TimeOnly(17, 0), new TimeOnly(18, 0)),
            H(DayOfWeek.Saturday, new TimeOnly(8, 0), new TimeOnly(9, 0))).ShouldBe([Local(18, 8), Local(18, 17)]);
    }

    [Fact]
    public void Only_inside_the_booking_window() =>
        FacilitySlots.OfDay([new(DayOfWeek.Friday, new TimeOnly(8, 0), new TimeOnly(10, 0))], Friday, 60, Skopje, Local(18, 7, 45), Rules)
            .Select(s => s.StartsAt).ShouldBe([Local(18, 9)], "booking closes 30 minutes before");
}
