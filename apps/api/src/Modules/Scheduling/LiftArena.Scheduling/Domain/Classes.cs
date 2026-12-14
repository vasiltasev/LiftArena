using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Scheduling.Domain;

/// <param name="Days">Weekdays it repeats on.</param>
/// <param name="StartTimeLocal">In the location's time zone.</param>
/// <param name="ValidUntil">Last day; null = until ended.</param>
internal sealed record ClassScheduleSettings(
    Guid ClassTypeId, Guid SpaceId, Guid TrainerGymUserId, IReadOnlyCollection<DayOfWeek> Days, TimeOnly StartTimeLocal, int DurationMinutes,
    int Capacity, int? MinParticipants, DateOnly ValidFrom, DateOnly? ValidUntil);

/// <summary>
/// A repeating class (#122, CLAUDE.md Module 3): "Spin, Mon / Wed / Fri 18:00, Studio A, Marko". Stored in the location's
/// local time, never UTC, so a class stays at 18:00 when the clocks change. A daily job turns it into
/// <see cref="ClassSession"/> rows 4 weeks ahead; members book sessions, not schedules.
/// </summary>
internal sealed class ClassSchedule : Entity, ITenantScoped, IVersioned
{
    private ClassSchedule(Guid gymId, Guid locationId)
    {
        GymId = gymId;
        LocationId = locationId;
    }

    public Guid GymId { get; private set; }

    public Guid LocationId { get; private set; }

    public Guid ClassTypeId { get; private set; }

    public Guid SpaceId { get; private set; }

    public Guid TrainerGymUserId { get; private set; }

    /// <summary>Mon = 1, Tue = 2, Wed = 4 … Sun = 64 (ERD <c>DaysOfWeekMask</c>).</summary>
    public int DaysOfWeekMask { get; private set; }

    public TimeOnly StartTimeLocal { get; private set; }

    public int DurationMinutes { get; private set; }

    public int Capacity { get; private set; }

    public int? MinParticipants { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    public DateOnly? ValidUntil { get; private set; }

    /// <summary>False once ended (DELETE); kept because past sessions point at it.</summary>
    public bool IsActive { get; private set; } = true;

    public uint Version { get; private set; }

    public static ClassSchedule Create(Guid gymId, Guid locationId, ClassScheduleSettings settings)
    {
        var schedule = new ClassSchedule(gymId, locationId);
        schedule.Change(settings);
        return schedule;
    }

    public void Change(ClassScheduleSettings s)
    {
        ClassTypeId = s.ClassTypeId;
        SpaceId = s.SpaceId;
        TrainerGymUserId = s.TrainerGymUserId;
        DaysOfWeekMask = Mask(s.Days);
        StartTimeLocal = s.StartTimeLocal;
        DurationMinutes = s.DurationMinutes;
        Capacity = s.Capacity;
        MinParticipants = s.MinParticipants;
        ValidFrom = s.ValidFrom;
        ValidUntil = s.ValidUntil;
    }

    public void End() => IsActive = false;

    public IReadOnlyList<DayOfWeek> Days =>
        [.. Enum.GetValues<DayOfWeek>().Where(d => (DaysOfWeekMask & Bit(d)) != 0).OrderBy(d => ((int)d + 6) % 7)];

    public bool RunsOn(DateOnly day) =>
        IsActive && day >= ValidFrom && (ValidUntil is null || day <= ValidUntil) && (DaysOfWeekMask & Bit(day.DayOfWeek)) != 0;

    public static int Mask(IEnumerable<DayOfWeek> days) => days.Aggregate(0, (mask, d) => mask | Bit(d));

    /// <summary>Monday is the first bit, as people at the gym count the week.</summary>
    private static int Bit(DayOfWeek day) => 1 << (((int)day + 6) % 7);
}

internal enum SessionStatus
{
    Scheduled,
    Cancelled,
    Completed,
}

/// <summary>
/// One class at one time (#122), in UTC. Made by the daily job from a <see cref="ClassSchedule"/>, or by hand as a
/// one-off. Changing a single session (substitute trainer, more spots) marks it edited, so later template changes leave
/// it alone. No two scheduled sessions share a space at the same time: a Postgres exclusion constraint guarantees it.
/// </summary>
internal sealed class ClassSession : Entity, ITenantScoped
{
    private ClassSession(Guid gymId, Guid locationId, Guid classTypeId)
    {
        GymId = gymId;
        LocationId = locationId;
        ClassTypeId = classTypeId;
    }

    public Guid GymId { get; private set; }

    public Guid LocationId { get; private set; }

    public Guid ClassTypeId { get; private set; }

    public Guid SpaceId { get; private set; }

    /// <summary>Null for one-off sessions.</summary>
    public Guid? ScheduleId { get; private set; }

    public Guid TrainerGymUserId { get; private set; }

    public DateTimeOffset StartsAt { get; private set; }

    public DateTimeOffset EndsAt { get; private set; }

    public int Capacity { get; private set; }

    public int? MinParticipants { get; private set; }

    /// <summary>Kept up to date by the booking statement (#123); 0 until then.</summary>
    public int BookedCount { get; private set; }

    public SessionStatus Status { get; private set; } = SessionStatus.Scheduled;

    public string? CancellationReason { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    /// <summary>Changed by hand: template changes no longer replace it.</summary>
    public bool IsEdited { get; private set; }

    /// <summary>Keep the class even below its minimum (#49): its trainer or a manager decided.</summary>
    public bool RunAnyway { get; private set; }

    /// <summary>When the minimum group size check ran (once per class).</summary>
    public DateTimeOffset? MinCheckedAt { get; private set; }

    public static ClassSession FromSchedule(ClassSchedule s, DateTimeOffset startsAt) => new(s.GymId, s.LocationId, s.ClassTypeId)
    {
        ScheduleId = s.Id,
        SpaceId = s.SpaceId,
        TrainerGymUserId = s.TrainerGymUserId,
        StartsAt = startsAt,
        EndsAt = startsAt.AddMinutes(s.DurationMinutes),
        Capacity = s.Capacity,
        MinParticipants = s.MinParticipants,
    };

    public static ClassSession OneOff(
        Guid gymId, Guid locationId, Guid classTypeId, Guid spaceId, Guid trainer, DateTimeOffset startsAt, int minutes, int capacity, int? minParticipants) =>
        new(gymId, locationId, classTypeId)
        {
            SpaceId = spaceId,
            TrainerGymUserId = trainer,
            StartsAt = startsAt,
            EndsAt = startsAt.AddMinutes(minutes),
            Capacity = capacity,
            MinParticipants = minParticipants,
        };

    public void Edit(Guid trainer, int capacity, int? minParticipants)
    {
        TrainerGymUserId = trainer;
        Capacity = capacity;
        MinParticipants = minParticipants;
        IsEdited = true;
    }

    /// <summary>A spot opened close to the class: tell everyone waiting that the first to claim it gets it (#124).</summary>
    public void OfferSpot(IReadOnlyList<Guid> waiting, DateTimeOffset now) => Raise(new Contracts.SpotOpenToClaim(Id, waiting, StartsAt, now));

    public void KeepEvenBelowMinimum() => RunAnyway = true;

    /// <summary>
    /// The minimum group size check (#49) at <c>MinGroupDecisionHours</c> before the start; the trainer hears either way.
    /// </summary>
    /// <returns>True when the class must be cancelled (too few booked and nobody chose to run it anyway).</returns>
    public bool CheckMinimum(DateTimeOffset now)
    {
        MinCheckedAt = now;
        var runs = MinParticipants is not { } min || BookedCount >= min || RunAnyway;
        Raise(new Contracts.MinimumGroupChecked(Id, TrainerGymUserId, BookedCount, MinParticipants ?? 0, runs, StartsAt, now));
        return !runs;
    }

    /// <summary>The class is over (#125): bookings still open become no-shows.</summary>
    public void Complete() => Status = SessionStatus.Completed;

    /// <param name="booked">The people booked, told by the event.</param>
    public void Cancel(string? reason, DateTimeOffset now, IReadOnlyList<Guid> booked)
    {
        Status = SessionStatus.Cancelled;
        CancellationReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        CancelledAt = now;
        Raise(new Contracts.ClassCancelled(Id, booked, CancellationReason, StartsAt, now));
    }
}

/// <summary>Local schedule times → UTC instants (pure, unit-tested; the DST cases live here).</summary>
internal static class SessionCalendar
{
    /// <summary>How far ahead sessions exist (CLAUDE.md: "about 4 weeks ahead").</summary>
    public const int DaysAhead = 28;

    /// <summary>The schedule's occurrences on the local days from <paramref name="from"/> to <paramref name="to"/> (both included).</summary>
    public static IEnumerable<DateTimeOffset> Starts(ClassSchedule schedule, TimeZoneInfo zone, DateOnly from, DateOnly to)
    {
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            if (schedule.RunsOn(day))
            {
                yield return ToUtc(day.ToDateTime(schedule.StartTimeLocal), zone);
            }
        }
    }

    /// <summary>
    /// A local wall-clock time to UTC. In the spring gap (02:30 doesn't exist) the class moves on by the gap, like the
    /// clocks do; in the autumn overlap (02:30 happens twice) it's the first one.
    /// </summary>
    public static DateTimeOffset ToUtc(DateTime local, TimeZoneInfo zone)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            var before = zone.GetUtcOffset(local.AddHours(-3));
            var after = zone.GetUtcOffset(local.AddHours(3));
            local = local.Add(after - before);
        }

        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    public static DateOnly Today(TimeZoneInfo zone, DateTimeOffset now) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
}
