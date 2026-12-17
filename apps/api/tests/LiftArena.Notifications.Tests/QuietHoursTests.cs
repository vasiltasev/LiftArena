using LiftArena.Notifications.InApp;

namespace LiftArena.Notifications.Tests;

/// <summary>#165: push messages wait from 22:00 until 08:00 in the gym's time.</summary>
public class QuietHoursTests
{
    private static readonly TimeZoneInfo Skopje = TimeZoneInfo.FindSystemTimeZoneById("Europe/Skopje");

    private static DateTimeOffset Local(int month, int day, int hour, int minute = 0, int offset = 1) => new(2026, month, day, hour, minute, 0, TimeSpan.FromHours(offset));

    [Fact]
    public void Daytime_goes_now() => QuietHours.NotBefore(Local(12, 17, 14), Skopje).ShouldBe(Local(12, 17, 14));

    [Fact]
    public void Late_evening_waits_for_the_next_morning() => QuietHours.NotBefore(Local(12, 17, 22, 30), Skopje).ShouldBe(Local(12, 18, 8));

    [Fact]
    public void Early_morning_waits_for_eight_the_same_day() => QuietHours.NotBefore(Local(12, 18, 3), Skopje).ShouldBe(Local(12, 18, 8));

    [Fact]
    public void The_boundaries()
    {
        QuietHours.NotBefore(Local(12, 18, 8), Skopje).ShouldBe(Local(12, 18, 8));
        QuietHours.NotBefore(Local(12, 17, 21, 59), Skopje).ShouldBe(Local(12, 17, 21, 59));
    }

    [Fact]
    public void The_night_the_clocks_go_forward_still_waits_for_local_eight() =>
        QuietHours.NotBefore(Local(3, 28, 23), Skopje).ShouldBe(Local(3, 29, 8, offset: 2), "summer time from 29 March: 08:00 is UTC+2");
}
