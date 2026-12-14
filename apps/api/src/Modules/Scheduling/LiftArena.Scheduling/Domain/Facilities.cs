using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;

namespace LiftArena.Scheduling.Domain;

/// <summary>
/// One bookable slot of a facility space (#127), created the first time someone books it (slots themselves are
/// calculated from the opening hours, never generated ahead). It exists for the counter: a place is taken with one atomic
/// UPDATE <c>booked_count + 1 WHERE booked_count &lt; capacity</c>, like a class spot, so a slot is never overbooked.
/// </summary>
internal sealed class FacilitySlot : Entity, ITenantScoped
{
    private FacilitySlot(Guid gymId, Guid spaceId)
    {
        GymId = gymId;
        SpaceId = spaceId;
    }

    public Guid GymId { get; private set; }

    public Guid SpaceId { get; private set; }

    public DateTimeOffset StartsAt { get; private set; }

    public DateTimeOffset EndsAt { get; private set; }

    public int Capacity { get; private set; }

    public int BookedCount { get; private set; }

    public static FacilitySlot For(Space space, DateTimeOffset startsAt, DateTimeOffset endsAt) => new(space.GymId, space.Id)
    {
        StartsAt = startsAt,
        EndsAt = endsAt,
        Capacity = space.SlotCapacity ?? space.Capacity,
    };
}

internal enum FacilityBookingStatus
{
    Booked,
    Cancelled,
    LateCancelled,
    Attended,
    NoShow,
}

/// <summary>A member's place in a facility slot (#127): paid through CanUse like a class, used when they scan in at the door.</summary>
internal sealed class FacilityBooking : Entity, ITenantScoped
{
    private FacilityBooking(Guid gymId, Guid spaceId, Guid slotId, Guid gymUserId)
    {
        GymId = gymId;
        SpaceId = spaceId;
        SlotId = slotId;
        GymUserId = gymUserId;
    }

    public Guid GymId { get; private set; }

    public Guid SpaceId { get; private set; }

    public Guid SlotId { get; private set; }

    public Guid GymUserId { get; private set; }

    public Guid? MemberPlanId { get; private set; }

    public DateTimeOffset StartsAt { get; private set; }

    public DateTimeOffset EndsAt { get; private set; }

    public FacilityBookingStatus Status { get; private set; }

    public DateTimeOffset BookedAt { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public static FacilityBooking Book(FacilitySlot slot, Guid gymUserId, DateTimeOffset now) => new(slot.GymId, slot.SpaceId, slot.Id, gymUserId)
    {
        StartsAt = slot.StartsAt,
        EndsAt = slot.EndsAt,
        Status = FacilityBookingStatus.Booked,
        BookedAt = now,
    };

    public void PaidBy(Guid memberPlanId) => MemberPlanId = memberPlanId;

    public void Cancel(bool inTime, DateTimeOffset now)
    {
        Status = inTime ? FacilityBookingStatus.Cancelled : FacilityBookingStatus.LateCancelled;
        CancelledAt = now;
    }

    public void Attend() => Status = FacilityBookingStatus.Attended;

    public void MissIt() => Status = FacilityBookingStatus.NoShow;
}

/// <summary>A slot as members see it: when, and how many places are left.</summary>
internal sealed record FacilitySlotTime(DateTimeOffset StartsAt, DateTimeOffset EndsAt);

/// <summary>
/// Facility slots of one local day (#127): the location's opening intervals cut into pieces of the space's slot length
/// from each opening time, inside the booking window. An interval closing at or before it opens runs into the next day.
/// Pure, so it's unit-tested.
/// </summary>
internal static class FacilitySlots
{
    public static List<FacilitySlotTime> OfDay(
        IEnumerable<OpeningHoursDto> hours, DateOnly day, int slotMinutes, TimeZoneInfo zone, DateTimeOffset now, BookingRules rules)
    {
        var earliest = now.AddMinutes(rules.BookingClosesMinutesBefore);
        var latest = now.AddDays(rules.BookingOpensDaysBefore);
        var length = TimeSpan.FromMinutes(slotMinutes);
        var slots = new List<FacilitySlotTime>();
        foreach (var h in hours.Where(h => h.Day == day.DayOfWeek))
        {
            var opens = day.ToDateTime(h.Opens);
            var closes = h.Closes <= h.Opens ? day.AddDays(1).ToDateTime(h.Closes) : day.ToDateTime(h.Closes);
            for (var start = opens; start + length <= closes; start += length)
            {
                var startsAt = SessionCalendar.ToUtc(start, zone);
                if (startsAt >= earliest && startsAt <= latest)
                {
                    slots.Add(new FacilitySlotTime(startsAt, SessionCalendar.ToUtc(start + length, zone)));
                }
            }
        }

        return [.. slots.DistinctBy(s => s.StartsAt).OrderBy(s => s.StartsAt)];
    }
}
