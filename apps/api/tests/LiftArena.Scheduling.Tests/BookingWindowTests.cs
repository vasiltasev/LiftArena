using LiftArena.Scheduling.Domain;
using LiftArena.Tenancy.Contracts;

namespace LiftArena.Scheduling.Tests;

/// <summary>#123: when a class can be booked and until when cancelling is free (defaults: opens 7 days, closes 30 min, cutoff 12 h).</summary>
public class BookingWindowTests
{
    private static readonly BookingRules Rules = new(7, 30, 12, 2, 3, 3, 30, 7, false);
    private static readonly DateTimeOffset Start = new(2027, 3, 10, 17, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(-7 * 24 * 60 - 1, "scheduling.booking_not_open")]
    [InlineData(-7 * 24 * 60, null)]
    [InlineData(-30, null)]
    [InlineData(-29, "scheduling.booking_closed")]
    public void Booking_opens_7_days_before_and_closes_30_minutes_before(int minutesFromStart, string? code) =>
        BookingWindow.CheckBooking(Start, Start.AddMinutes(minutesFromStart), Rules)?.Code.ShouldBe(code);

    [Fact]
    public void Cancelling_is_free_until_12_hours_before()
    {
        BookingWindow.CancelsInTime(Start, Start.AddHours(-12), Rules).ShouldBeTrue();
        BookingWindow.CancelsInTime(Start, Start.AddHours(-12).AddMinutes(1), Rules).ShouldBeFalse();
    }
}
