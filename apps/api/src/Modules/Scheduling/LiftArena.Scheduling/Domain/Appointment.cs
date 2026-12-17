using LiftArena.Scheduling.Contracts;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;

namespace LiftArena.Scheduling.Domain;

/// <summary>Requested → Confirmed / Declined / Expired; Confirmed → Completed / NoShow; Requested or Confirmed → Cancelled.</summary>
internal enum AppointmentStatus
{
    Requested,
    Confirmed,
    Declined,
    Expired,
    Cancelled,
    Completed,
    NoShow,
}

/// <summary>
/// A 1:1 session with a provider (#126, flow 6: personal training, massage, physio). Services that need the provider's
/// approval start as <see cref="AppointmentStatus.Requested"/> (the slot is held and the use counted) until the provider
/// answers or <see cref="RespondBy"/> passes; others are confirmed at once. Active ones (Requested, Confirmed) can't
/// overlap for one provider: a Postgres exclusion constraint guards that.
/// </summary>
internal sealed class Appointment : Entity, ITenantScoped
{
    private Appointment(Guid gymId, Guid locationId, Guid serviceId, Guid providerGymUserId, Guid memberGymUserId)
    {
        GymId = gymId;
        LocationId = locationId;
        ServiceId = serviceId;
        ProviderGymUserId = providerGymUserId;
        MemberGymUserId = memberGymUserId;
    }

    public Guid GymId { get; private set; }

    public Guid LocationId { get; private set; }

    public Guid ServiceId { get; private set; }

    public Guid ProviderGymUserId { get; private set; }

    public Guid MemberGymUserId { get; private set; }

    /// <summary>The recurring series it belongs to (#188), if any. Each appointment can still be cancelled on its own.</summary>
    public Guid? SeriesId { get; private set; }

    /// <summary>The plan the use was counted on (null until Billing has recorded it).</summary>
    public Guid? MemberPlanId { get; private set; }

    public DateTimeOffset StartsAt { get; private set; }

    public DateTimeOffset EndsAt { get; private set; }

    public AppointmentStatus Status { get; private set; }

    public string? Notes { get; private set; }

    public DateTimeOffset RequestedAt { get; private set; }

    /// <summary>Requests expire unanswered at this moment (the approval timeout or the start, whichever is first).</summary>
    public DateTimeOffset? RespondBy { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public Guid? CancelledByGymUserId { get; private set; }

    public string? CancellationReason { get; private set; }

    /// <summary>When the 2-hour reminder went out (#167), so it goes once.</summary>
    public DateTimeOffset? RemindedAt { get; private set; }

    public void Remind(DateTimeOffset now)
    {
        RemindedAt = now;
        Raise(new AppointmentStartingSoon(Id, ProviderGymUserId, MemberGymUserId, StartsAt, now));
    }

    public bool IsActive => Status is AppointmentStatus.Requested or AppointmentStatus.Confirmed;

    public static Appointment Create(
        Guid gymId, Guid locationId, Guid serviceId, Guid provider, Guid member, DateTimeOffset startsAt, int minutes, bool needsApproval,
        string? notes, DateTimeOffset now, int approvalTimeoutHours)
    {
        var deadline = now.AddHours(approvalTimeoutHours);
        return new(gymId, locationId, serviceId, provider, member)
        {
            StartsAt = startsAt,
            EndsAt = startsAt.AddMinutes(minutes),
            Status = needsApproval ? AppointmentStatus.Requested : AppointmentStatus.Confirmed,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            RequestedAt = now,
            RespondBy = needsApproval ? (deadline < startsAt ? deadline : startsAt) : null,
            DecidedAt = needsApproval ? null : now,
        };
    }

    public void InSeries(Guid seriesId) => SeriesId = seriesId;

    /// <summary>Billing counted the use on this plan; the provider (or member) hears about it from the event.</summary>
    public void PaidBy(Guid memberPlanId)
    {
        MemberPlanId = memberPlanId;
        Raise(Status == AppointmentStatus.Requested
            ? new AppointmentRequested(Id, ProviderGymUserId, MemberGymUserId, ServiceId, StartsAt, RequestedAt)
            : new AppointmentConfirmed(Id, ProviderGymUserId, MemberGymUserId, ServiceId, StartsAt, RequestedAt));
    }

    public bool CanBeAnswered(DateTimeOffset now) => Status == AppointmentStatus.Requested && RespondBy > now;

    public void Approve(DateTimeOffset now)
    {
        Status = AppointmentStatus.Confirmed;
        DecidedAt = now;
        Raise(new AppointmentConfirmed(Id, ProviderGymUserId, MemberGymUserId, ServiceId, StartsAt, now));
    }

    public void Decline(string? reason, DateTimeOffset now)
    {
        Status = AppointmentStatus.Declined;
        DecidedAt = now;
        CancellationReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        Raise(new AppointmentDeclined(Id, ProviderGymUserId, MemberGymUserId, StartsAt, now));
    }

    public void Expire(DateTimeOffset now)
    {
        Status = AppointmentStatus.Expired;
        DecidedAt = now;
        Raise(new AppointmentExpired(Id, ProviderGymUserId, MemberGymUserId, StartsAt, now));
    }

    public void Cancel(Guid by, string? reason, DateTimeOffset now)
    {
        Status = AppointmentStatus.Cancelled;
        CancelledByGymUserId = by;
        CancellationReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        DecidedAt ??= now;
        Raise(new AppointmentCancelled(Id, ProviderGymUserId, MemberGymUserId, by, StartsAt, now));
    }

    /// <summary>After the start, a confirmed appointment is marked as held or missed (provider or manager).</summary>
    public void Finish(bool cameIn) => Status = cameIn ? AppointmentStatus.Completed : AppointmentStatus.NoShow;
}

/// <summary>A weekly available interval of a provider, as slots need it (from <c>staff_availability</c>).</summary>
internal sealed record AvailableHours(Guid LocationId, DayOfWeek Day, TimeOnly Start, TimeOnly End, DateOnly? ValidFrom, DateOnly? ValidUntil);

/// <summary>A free slot: where and when (UTC).</summary>
internal sealed record Slot(Guid LocationId, DateTimeOffset StartsAt, DateTimeOffset EndsAt);

/// <summary>
/// Free appointment slots (#126), calculated and never stored: the provider's weekly hours on each local day, cut into
/// pieces of the service's length from the start of each interval, minus anything overlapping their active appointments
/// or the classes they teach, and only inside the gym's booking window. Pure, so it's unit-tested.
/// </summary>
internal static class AppointmentSlots
{
    public static List<Slot> Compute(
        IEnumerable<AvailableHours> hours, IReadOnlyCollection<(DateTimeOffset Start, DateTimeOffset End)> busy, int minutes,
        DateOnly from, DateOnly to, Func<Guid, TimeZoneInfo> zoneOf, DateTimeOffset now, BookingRules rules)
    {
        var earliest = now.AddMinutes(rules.BookingClosesMinutesBefore);
        var latest = now.AddDays(rules.BookingOpensDaysBefore);
        var length = TimeSpan.FromMinutes(minutes);
        var slots = new List<Slot>();
        var list = hours.ToList();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            foreach (var h in list.Where(h => h.Day == day.DayOfWeek && (h.ValidFrom is null || h.ValidFrom <= day) && (h.ValidUntil is null || day <= h.ValidUntil)))
            {
                var zone = zoneOf(h.LocationId);
                for (var start = h.Start; ; start = start.Add(length))
                {
                    var localEnd = day.ToDateTime(start).Add(length);
                    if (localEnd > day.ToDateTime(h.End) || start < h.Start /* wrapped past midnight */)
                    {
                        break;
                    }

                    var startsAt = SessionCalendar.ToUtc(day.ToDateTime(start), zone);
                    var endsAt = SessionCalendar.ToUtc(localEnd, zone);
                    if (startsAt >= earliest && startsAt <= latest && !busy.Any(b => b.Start < endsAt && startsAt < b.End))
                    {
                        slots.Add(new Slot(h.LocationId, startsAt, endsAt));
                    }
                }
            }
        }

        return [.. slots.DistinctBy(s => s.StartsAt).OrderBy(s => s.StartsAt)];
    }
}
