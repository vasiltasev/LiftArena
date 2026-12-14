using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.CheckIn.Domain;

internal enum TimeClockAction
{
    ClockedIn,
    ClockedOut,
}

/// <summary>
/// One stretch of work (#131, CLAUDE.md Module 4 "Staff time clock"): a staff member's TimeClock QR scanned at the desk
/// or a kiosk at a location they work at opens it, the next scan the same day closes it. One left open past the end of
/// the day is flagged for the manager, who corrects the times with a reason; the original times are kept.
/// </summary>
internal sealed class TimeClockEntry : Entity, ITenantScoped
{
    private TimeClockEntry(Guid gymId, Guid locationId, Guid gymUserId)
    {
        GymId = gymId;
        LocationId = locationId;
        GymUserId = gymUserId;
    }

    public Guid GymId { get; private set; }

    public Guid LocationId { get; private set; }

    public Guid GymUserId { get; private set; }

    public DateTimeOffset ClockInAt { get; private set; }

    public DateTimeOffset? ClockOutAt { get; private set; }

    public CheckInMethod Method { get; private set; }

    public DateTimeOffset? OriginalClockInAt { get; private set; }

    public DateTimeOffset? OriginalClockOutAt { get; private set; }

    public Guid? EditedByGymUserId { get; private set; }

    public string? EditReason { get; private set; }

    public DateTimeOffset? EditedAt { get; private set; }

    public static TimeClockEntry ClockIn(Guid gymId, Guid locationId, Guid gymUserId, DateTimeOffset at, CheckInMethod method) =>
        new(gymId, locationId, gymUserId) { ClockInAt = at, Method = method };

    public void ClockOut(DateTimeOffset at) => ClockOutAt = at;

    /// <summary>A manager's correction: the first edit keeps the times as they were scanned.</summary>
    public void Correct(DateTimeOffset clockIn, DateTimeOffset? clockOut, Guid by, string reason, DateTimeOffset now)
    {
        if (EditedAt is null)
        {
            OriginalClockInAt = ClockInAt;
            OriginalClockOutAt = ClockOutAt;
        }

        ClockInAt = clockIn;
        ClockOutAt = clockOut;
        EditedByGymUserId = by;
        EditReason = reason;
        EditedAt = now;
    }

    /// <summary>Still open after the local day it started on ended: someone forgot to clock out.</summary>
    public bool NeedsReview(DateTimeOffset now, TimeZoneInfo zone) =>
        ClockOutAt is null && DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ClockInAt, zone).DateTime) < DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
}

/// <summary>What a TimeClock scan did (not a check-in: it isn't counted as someone entering the gym).</summary>
internal sealed record TimeClockResult(Guid LocationId, DateTimeOffset At, CheckInMethod Method, Guid GymUserId, DenialReason? Denial, TimeClockAction? Action, Guid? EntryId);

/// <summary>A scan is either an entry (a check-in) or a staff time clock scan.</summary>
internal sealed record ScanResult(CheckInRecord? CheckIn, TimeClockResult? Clock);
