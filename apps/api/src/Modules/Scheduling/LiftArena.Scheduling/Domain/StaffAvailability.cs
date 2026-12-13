using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Scheduling.Domain;

/// <summary>
/// Which appointment services a staff member offers (#121, ERD <c>ServiceProvider</c>; named StaffService in code because .NET already has a ServiceProvider): "Marko: personal training",
/// "Elena: massage". Members book only these people for that service.
/// </summary>
internal sealed class StaffService : Audited, ITenantScoped
{
    private StaffService(Guid gymId, Guid serviceId, Guid gymUserId)
    {
        GymId = gymId;
        ServiceId = serviceId;
        GymUserId = gymUserId;
    }

    public Guid GymId { get; private set; }

    public Guid ServiceId { get; private set; }

    public Guid GymUserId { get; private set; }

    public static StaffService For(Guid gymId, Guid serviceId, Guid gymUserId) => new(gymId, serviceId, gymUserId);
}

/// <param name="ValidFrom">First day these hours apply (null: already).</param>
/// <param name="ValidUntil">Last day they apply (null: until changed).</param>
internal sealed record AvailabilityInterval(Guid LocationId, DayOfWeek Day, TimeOnly Start, TimeOnly End, DateOnly? ValidFrom, DateOnly? ValidUntil);

/// <summary>
/// When a staff member works (#121): weekly intervals per location in the location's local time (stored local, like
/// class templates, so clocks changing never moves someone's hours), optionally only between two dates (summer hours).
/// Appointment slots are cut from these hours (#126); semi-personal members see them as "when my trainer is in".
/// </summary>
internal sealed class StaffAvailability : Entity, ITenantScoped
{
    private StaffAvailability(Guid gymId, Guid gymUserId)
    {
        GymId = gymId;
        GymUserId = gymUserId;
    }

    public Guid GymId { get; private set; }

    public Guid GymUserId { get; private set; }

    public Guid LocationId { get; private set; }

    public DayOfWeek DayOfWeek { get; private set; }

    public TimeOnly StartTimeLocal { get; private set; }

    public TimeOnly EndTimeLocal { get; private set; }

    public DateOnly? ValidFrom { get; private set; }

    public DateOnly? ValidUntil { get; private set; }

    public static StaffAvailability From(Guid gymId, Guid gymUserId, AvailabilityInterval interval) => new(gymId, gymUserId)
    {
        LocationId = interval.LocationId,
        DayOfWeek = interval.Day,
        StartTimeLocal = interval.Start,
        EndTimeLocal = interval.End,
        ValidFrom = interval.ValidFrom,
        ValidUntil = interval.ValidUntil,
    };

    public AvailabilityInterval ToInterval() => new(LocationId, DayOfWeek, StartTimeLocal, EndTimeLocal, ValidFrom, ValidUntil);
}

/// <summary>The rules for a whole week of availability, checked together (pure, unit-tested).</summary>
internal static class AvailabilityRules
{
    public const int MaxIntervals = 50;

    /// <returns>The error code of the first problem, or null.</returns>
    public static string? Check(IReadOnlyList<AvailabilityInterval> intervals, IReadOnlyCollection<Guid> workLocations)
    {
        if (intervals.Count > MaxIntervals)
        {
            return SchedulingErrors.AvailabilityTooMany;
        }

        foreach (var interval in intervals)
        {
            if (interval.Start >= interval.End)
            {
                return SchedulingErrors.AvailabilityTimeInvalid; // ends the same day, after it starts (no overnight hours)
            }

            if (interval.ValidFrom is { } from && interval.ValidUntil is { } until && until < from)
            {
                return SchedulingErrors.AvailabilityDatesInvalid;
            }

            if (!workLocations.Contains(interval.LocationId))
            {
                return SchedulingErrors.AvailabilityLocationInvalid; // only where they work
            }
        }

        // One person can't be in two places at once: same weekday, times overlap, and the date ranges overlap.
        for (var i = 0; i < intervals.Count; i++)
        {
            for (var j = i + 1; j < intervals.Count; j++)
            {
                if (Overlap(intervals[i], intervals[j]))
                {
                    return SchedulingErrors.AvailabilityOverlap;
                }
            }
        }

        return null;
    }

    private static bool Overlap(AvailabilityInterval a, AvailabilityInterval b) =>
        a.Day == b.Day
        && a.Start < b.End && b.Start < a.End
        && (a.ValidFrom ?? DateOnly.MinValue) <= (b.ValidUntil ?? DateOnly.MaxValue)
        && (b.ValidFrom ?? DateOnly.MinValue) <= (a.ValidUntil ?? DateOnly.MaxValue);
}
