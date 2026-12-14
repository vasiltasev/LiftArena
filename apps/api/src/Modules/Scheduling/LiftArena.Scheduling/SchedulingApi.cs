using LiftArena.Scheduling.Contracts;
using LiftArena.Scheduling.Domain;
using LiftArena.Scheduling.Features;
using LiftArena.Scheduling.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LiftArena.Scheduling;

internal sealed partial class SchedulingApi(
    SchedulingDbContext db, IServiceScopeFactory scopes, ITenancyApi tenancy, TimeProvider clock, ILogger<SchedulingApi> logger) : ISchedulingApi
{
    public async Task<bool> IsServiceInUseAsync(Guid serviceId, CancellationToken cancellationToken) =>
        await db.ClassTypes.AnyAsync(t => t.IsActive && t.ServiceId == serviceId, cancellationToken)
        || await db.Spaces.AnyAsync(s => s.IsActive && s.ServiceId == serviceId, cancellationToken);

    public async Task CreateUpcomingSessionsAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        foreach (var gym in await tenancy.GetAllGymsAsync(cancellationToken))
        {
            // One scope per gym: the gym is selected before any query, so row-level security lets the rows through.
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym.Id);
            var gymDb = scope.ServiceProvider.GetRequiredService<SchedulingDbContext>();
            foreach (var schedule in await gymDb.ClassSchedules.Where(s => s.IsActive).ToListAsync(cancellationToken))
            {
                var zoneId = await tenancy.GetLocationTimeZoneAsync(gym.Id, schedule.LocationId, cancellationToken) ?? "Europe/Skopje";
                var (created, clashed) = await SessionGeneration.FillLenientlyAsync(gymDb, schedule, TimeZoneInfo.FindSystemTimeZoneById(zoneId), now, cancellationToken);
                if (clashed > 0)
                {
                    LogClashes(logger, schedule.Id, clashed);
                }

                if (created > 0)
                {
                    LogCreated(logger, schedule.Id, created);
                }
            }
        }
    }

    public async Task CloseFinishedSessionsAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        foreach (var gym in await tenancy.GetAllGymsAsync(cancellationToken))
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym.Id);
            var gymDb = scope.ServiceProvider.GetRequiredService<SchedulingDbContext>();
            var finished = await gymDb.ClassSessions.Where(s => s.Status == SessionStatus.Scheduled && s.EndsAt <= now).ToListAsync(cancellationToken);
            if (finished.Count == 0)
            {
                continue;
            }

            var ids = finished.Select(s => s.Id).ToList();
            var open = await gymDb.ClassBookings.Where(b => ids.Contains(b.ClassSessionId) && b.Status == BookingStatus.Booked).ToListAsync(cancellationToken);
            open.ForEach(b => b.MarkNoShow());
            finished.ForEach(s => s.Complete());
            (await gymDb.Waitlist.Where(e => ids.Contains(e.ClassSessionId) && e.Status == WaitlistStatus.Waiting).ToListAsync(cancellationToken)).ForEach(e => e.Expire());
            await gymDb.SaveChangesAsync(cancellationToken);
            foreach (var person in open.Select(b => b.GymUserId).Distinct())
            {
                await Attendance.BlockIfNeededAsync(gymDb, tenancy, gym.Id, person, now, cancellationToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Class schedule {ScheduleId}: {Count} sessions skipped, their space is taken")]
    private static partial void LogClashes(ILogger logger, Guid scheduleId, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Class schedule {ScheduleId}: {Count} sessions created")]
    private static partial void LogCreated(ILogger logger, Guid scheduleId, int count);
}
