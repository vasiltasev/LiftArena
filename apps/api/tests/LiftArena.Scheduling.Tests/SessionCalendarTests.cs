using LiftArena.Scheduling.Domain;

namespace LiftArena.Scheduling.Tests;

/// <summary>#122: schedules are local times; sessions are UTC instants, also in the weeks the clocks change (Skopje).</summary>
public class SessionCalendarTests
{
    private static readonly TimeZoneInfo Skopje = TimeZoneInfo.FindSystemTimeZoneById("Europe/Skopje");

    private static ClassSchedule Schedule(string start, DayOfWeek[] days, string from = "2027-01-01", string? until = null) =>
        ClassSchedule.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), new ClassScheduleSettings(
            Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), days, TimeOnly.Parse(start), 45, 12, null,
            DateOnly.Parse(from), until is null ? null : DateOnly.Parse(until)));

    private static readonly DayOfWeek[] EveryDay = Enum.GetValues<DayOfWeek>();

    [Fact]
    public void An_evening_class_stays_at_18_00_local_across_the_spring_change()
    {
        // Clocks go forward on Sunday 28 March 2027: 18:00 is 17:00 UTC before, 16:00 UTC after.
        var starts = SessionCalendar.Starts(Schedule("18:00", EveryDay), Skopje, DateOnly.Parse("2027-03-27"), DateOnly.Parse("2027-03-29")).ToList();

        starts.Select(s => s.UtcDateTime.ToString("yyyy-MM-dd HH:mm")).ShouldBe(["2027-03-27 17:00", "2027-03-28 16:00", "2027-03-29 16:00"]);
        starts.ShouldAllBe(s => TimeZoneInfo.ConvertTime(s, Skopje).Hour == 18);
    }

    [Fact]
    public void An_evening_class_stays_at_18_00_local_across_the_autumn_change()
    {
        var starts = SessionCalendar.Starts(Schedule("18:00", EveryDay), Skopje, DateOnly.Parse("2027-10-30"), DateOnly.Parse("2027-11-01")).ToList();

        starts.Select(s => s.UtcDateTime.ToString("yyyy-MM-dd HH:mm")).ShouldBe(["2027-10-30 16:00", "2027-10-31 17:00", "2027-11-01 17:00"]);
    }

    [Fact]
    public void A_time_skipped_by_the_spring_change_moves_on_like_the_clocks()
    {
        // 02:30 doesn't exist on 28 March 2027 (02:00 → 03:00): the class is at 03:30 local = 01:30 UTC.
        SessionCalendar.ToUtc(new DateTime(2027, 3, 28, 2, 30, 0), Skopje).UtcDateTime.ShouldBe(new DateTime(2027, 3, 28, 1, 30, 0));
    }

    [Fact]
    public void A_time_that_happens_twice_in_autumn_is_the_first_one()
    {
        // 02:30 happens twice on 31 October 2027: the first (summer time, +2) = 00:30 UTC.
        SessionCalendar.ToUtc(new DateTime(2027, 10, 31, 2, 30, 0), Skopje).UtcDateTime.ShouldBe(new DateTime(2027, 10, 31, 0, 30, 0));
    }

    [Fact]
    public void Only_the_chosen_weekdays_between_the_first_and_last_day()
    {
        var schedule = Schedule("07:00", [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday], from: "2027-01-05", until: "2027-01-13");
        schedule.Days.ShouldBe([DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday]);
        schedule.DaysOfWeekMask.ShouldBe(1 | 4 | 16);

        // Mon 4 Jan is before the first day; Wed 6, Fri 8, Mon 11, Wed 13; Fri 15 is after the last.
        SessionCalendar.Starts(schedule, Skopje, DateOnly.Parse("2027-01-04"), DateOnly.Parse("2027-01-15"))
            .Select(s => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(s, Skopje).DateTime).Day).ShouldBe([6, 8, 11, 13]);
    }
}
