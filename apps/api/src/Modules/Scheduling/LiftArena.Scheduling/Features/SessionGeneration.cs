using LiftArena.Scheduling.Domain;
using LiftArena.Scheduling.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LiftArena.Scheduling.Features;

/// <summary>
/// Turns a schedule into sessions for the next <see cref="SessionCalendar.DaysAhead"/> days (#122). Idempotent: an
/// occurrence that already exists (unique schedule + start) is skipped, so the daily job can run any number of times.
/// </summary>
internal static class SessionGeneration
{
    /// <summary>Exclusion constraint violated: another session uses the space then.</summary>
    public const string SpaceTakenState = "23P01";

    public static List<DateTimeOffset> Missing(ClassSchedule schedule, TimeZoneInfo zone, DateTimeOffset now, IReadOnlyCollection<DateTimeOffset> existing)
    {
        var today = SessionCalendar.Today(zone, now);
        return [.. SessionCalendar.Starts(schedule, zone, today, today.AddDays(SessionCalendar.DaysAhead)).Where(s => s > now && !existing.Contains(s))];
    }

    /// <summary>
    /// For a change made by staff: all missing sessions or none. A clash with another session in the space is answered
    /// with its start time (checked first so the answer is exact; the constraint stays the guarantee).
    /// </summary>
    public static async Task<DateTimeOffset?> FillAllOrNothingAsync(SchedulingDbContext db, ClassSchedule schedule, TimeZoneInfo zone, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var existing = await db.ClassSessions.Where(x => x.ScheduleId == schedule.Id).Select(x => x.StartsAt).ToListAsync(cancellationToken);
        var starts = Missing(schedule, zone, now, existing);
        if (starts.Count == 0)
        {
            return null;
        }

        var last = starts.Max().AddMinutes(schedule.DurationMinutes);
        var taken = await db.ClassSessions.AsNoTracking()
            .Where(x => x.SpaceId == schedule.SpaceId && x.Status == SessionStatus.Scheduled && x.StartsAt < last && x.EndsAt > starts.Min())
            .Select(x => new { x.StartsAt, x.EndsAt }).ToListAsync(cancellationToken);
        foreach (var start in starts)
        {
            var end = start.AddMinutes(schedule.DurationMinutes);
            if (taken.Any(t => t.StartsAt < end && start < t.EndsAt))
            {
                return start;
            }
        }

        db.ClassSessions.AddRange(starts.Select(s => ClassSession.FromSchedule(schedule, s)));
        return null;
    }

    /// <summary>
    /// For the daily job: one session at a time, so a clash (or a run racing another) skips only that occurrence.
    /// </summary>
    /// <returns>How many were created and how many clashed.</returns>
    public static async Task<(int Created, int Clashed)> FillLenientlyAsync(SchedulingDbContext db, ClassSchedule schedule, TimeZoneInfo zone, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var existing = await db.ClassSessions.Where(x => x.ScheduleId == schedule.Id).Select(x => x.StartsAt).ToListAsync(cancellationToken);
        int created = 0, clashed = 0;
        foreach (var start in Missing(schedule, zone, now, existing))
        {
            var session = ClassSession.FromSchedule(schedule, start);
            db.ClassSessions.Add(session);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                created++;
            }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: SpaceTakenState or PostgresErrorCodes.UniqueViolation })
            {
                db.Entry(session).State = EntityState.Detached;
                clashed++;
            }
        }

        return (created, clashed);
    }
}
