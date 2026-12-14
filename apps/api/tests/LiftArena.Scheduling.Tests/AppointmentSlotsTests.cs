using LiftArena.Scheduling.Domain;
using LiftArena.Tenancy.Contracts;

namespace LiftArena.Scheduling.Tests;

/// <summary>#126: free slots = weekly hours cut by the service's length, minus busy times, inside the booking window.</summary>
public class AppointmentSlotsTests
{
    private static readonly Guid Centar = Guid.CreateVersion7();
    private static readonly TimeZoneInfo Skopje = TimeZoneInfo.FindSystemTimeZoneById("Europe/Skopje");
    private static readonly BookingRules Rules = new(7, 30, 12, 2, 3, 3, 30, 7, false);
    private static readonly DateOnly Tuesday = new(2026, 12, 15);

    // Monday 14 December 2026, 10:00 in Skopje (UTC+1).
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    private static List<Slot> Compute(int minutes, IReadOnlyCollection<(DateTimeOffset, DateTimeOffset)>? busy = null, DateTimeOffset? now = null, params AvailableHours[] hours) =>
        AppointmentSlots.Compute(hours, busy ?? [], minutes, Tuesday, Tuesday, _ => Skopje, now ?? Now, Rules);

    private static AvailableHours Hours(string start, string end, DateOnly? from = null, DateOnly? until = null) =>
        new(Centar, DayOfWeek.Tuesday, TimeOnly.Parse(start), TimeOnly.Parse(end), from, until);

    private static DateTimeOffset Local(int hour, int minute = 0) => new(2026, 12, 15, hour, minute, 0, TimeSpan.FromHours(1));

    [Fact]
    public void Hours_are_cut_into_pieces_of_the_services_length_in_local_time() =>
        Compute(45, null, null, Hours("09:00", "11:00")).Select(s => s.StartsAt).ShouldBe([Local(9), Local(9, 45)], "the third would end after 11:00");

    [Fact]
    public void Busy_times_remove_every_slot_they_overlap() =>
        Compute(60, [(Local(9, 30), Local(10, 15))], null, Hours("08:00", "12:00")).Select(s => s.StartsAt).ShouldBe([Local(8), Local(11)]);

    [Fact]
    public void Only_inside_the_booking_window()
    {
        Compute(60, null, Local(8, 45), Hours("08:00", "11:00")).Select(s => s.StartsAt).ShouldBe([Local(10)], "booking closes 30 minutes before");
        Compute(60, null, Now.AddDays(-7), Hours("08:00", "10:00")).ShouldBeEmpty("booking opens 7 days before");
    }

    [Fact]
    public void Hours_count_only_between_their_dates() =>
        Compute(60, null, null, Hours("08:00", "09:00", until: Tuesday.AddDays(-1)), Hours("12:00", "13:00", from: Tuesday)).Select(s => s.StartsAt).ShouldBe([Local(12)]);
}
