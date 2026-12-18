using LiftArena.Billing.Contracts;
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
    SchedulingDbContext db, IServiceScopeFactory scopes, ITenancyApi tenancy, IBillingApi billing, TimeProvider clock, ILogger<SchedulingApi> logger) : ISchedulingApi
{
    public async Task<SchedulingDayStats> GetDayStatsAsync(DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken)
    {
        var sessions = await db.ClassSessions.AsNoTracking()
            .Where(s => s.StartsAt >= start && s.StartsAt < end && s.Status != SessionStatus.Cancelled)
            .Select(s => new { s.Id, s.LocationId, s.ClassTypeId, s.TrainerGymUserId, s.Capacity }).ToListAsync(cancellationToken);
        var ids = sessions.Select(s => s.Id).ToList();
        var bookings = await db.ClassBookings.AsNoTracking()
            .Where(b => ids.Contains(b.ClassSessionId) && b.Status != BookingStatus.Cancelled)
            .Select(b => new { b.ClassSessionId, b.Status }).ToListAsync(cancellationToken);
        var appointments = await db.Appointments.AsNoTracking()
            .Where(a => a.StartsAt >= start && a.StartsAt < end
                && (a.Status == AppointmentStatus.Confirmed || a.Status == AppointmentStatus.Completed || a.Status == AppointmentStatus.NoShow))
            .Select(a => new { a.LocationId, a.ProviderGymUserId, a.StartsAt, a.EndsAt }).ToListAsync(cancellationToken);
        var typeNames = await db.ClassTypes.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name, cancellationToken);
        var sessionOf = sessions.ToDictionary(s => s.Id);

        var locations = sessions.Select(s => s.LocationId).Concat(appointments.Select(a => a.LocationId)).Distinct()
            .Select(location => new LocationClassStats(
                location,
                bookings.Count(b => sessionOf[b.ClassSessionId].LocationId == location),
                sessions.Where(s => s.LocationId == location).Sum(s => s.Capacity),
                bookings.Count(b => sessionOf[b.ClassSessionId].LocationId == location && b.Status == BookingStatus.NoShow),
                appointments.Count(a => a.LocationId == location)))
            .ToList();
        var classTypes = sessions.GroupBy(s => s.ClassTypeId)
            .Select(g => new ClassTypeStats(typeNames.GetValueOrDefault(g.Key, ""), bookings.Count(b => sessionOf[b.ClassSessionId].ClassTypeId == g.Key), g.Sum(s => s.Capacity)))
            .ToList();
        var trainers = sessions.Select(s => s.TrainerGymUserId)
            .Concat(appointments.Select(a => a.ProviderGymUserId)).Distinct()
            .Select(t => new TrainerStats(
                t,
                sessions.Count(s => s.TrainerGymUserId == t),
                (int)appointments.Where(a => a.ProviderGymUserId == t).Sum(a => (a.EndsAt - a.StartsAt).TotalMinutes)))
            .ToList();
        return new SchedulingDayStats(locations, classTypes, trainers);
    }

    public async Task<IReadOnlyList<Guid>> AttendedClassTypesAsync(
        IReadOnlyCollection<Guid> gymUserIds, IReadOnlyCollection<Guid> classTypeIds, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var people = gymUserIds.ToList();
        var types = classTypeIds.ToList();
        return await (
                from b in db.ClassBookings.AsNoTracking()
                join s in db.ClassSessions.AsNoTracking() on b.ClassSessionId equals s.Id
                where people.Contains(b.GymUserId) && types.Contains(s.ClassTypeId) && b.Status == BookingStatus.Attended && s.StartsAt >= since
                select b.GymUserId)
            .Distinct().ToListAsync(cancellationToken);
    }

    public async Task<bool> IsServiceInUseAsync(Guid serviceId, CancellationToken cancellationToken) =>
        await db.ClassTypes.AnyAsync(t => t.IsActive && t.ServiceId == serviceId, cancellationToken)
        || await db.Spaces.AnyAsync(s => s.IsActive && s.ServiceId == serviceId, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, DeliveredWork>> GetDeliveredWorkAsync(DateTimeOffset from, DateTimeOffset to, Guid? locationId, CancellationToken cancellationToken)
    {
        var classes = await db.ClassSessions.AsNoTracking()
            .Where(s => s.Status == SessionStatus.Completed && s.StartsAt >= from && s.StartsAt < to && (locationId == null || s.LocationId == locationId))
            .GroupBy(s => s.TrainerGymUserId).Select(g => new { Id = g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        var appointments = await db.Appointments.AsNoTracking()
            .Where(a => a.Status == AppointmentStatus.Completed && a.StartsAt >= from && a.StartsAt < to && (locationId == null || a.LocationId == locationId))
            .GroupBy(a => a.ProviderGymUserId).Select(g => new { Id = g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        return classes.Select(c => c.Id).Union(appointments.Select(a => a.Id)).ToDictionary(
            id => id,
            id => new DeliveredWork(classes.FirstOrDefault(c => c.Id == id)?.Count ?? 0, appointments.FirstOrDefault(a => a.Id == id)?.Count ?? 0));
    }

    public async Task<ActivitySummary?> GetActivityAsync(Guid classSessionOrAppointmentId, CancellationToken cancellationToken)
    {
        var session = await (
            from s in db.ClassSessions.AsNoTracking()
            join t in db.ClassTypes.AsNoTracking() on s.ClassTypeId equals t.Id
            where s.Id == classSessionOrAppointmentId
            select new ActivitySummary(t.Name, s.StartsAt, s.LocationId)).FirstOrDefaultAsync(cancellationToken);
        if (session is not null)
        {
            return session;
        }

        var appointment = await db.Appointments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == classSessionOrAppointmentId, cancellationToken);
        if (appointment is null)
        {
            return null;
        }

        var service = (await billing.GetServicesAsync(cancellationToken)).FirstOrDefault(s => s.Id == appointment.ServiceId);
        return new ActivitySummary(service?.Name ?? "", appointment.StartsAt, appointment.LocationId);
    }

    public async Task SendRemindersAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var until = now.AddHours(2);
        foreach (var gym in await tenancy.GetAllGymsAsync(cancellationToken))
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym.Id);
            var gymDb = scope.ServiceProvider.GetRequiredService<SchedulingDbContext>();
            var bookings = await (
                from b in gymDb.ClassBookings
                join s in gymDb.ClassSessions on b.ClassSessionId equals s.Id
                where b.Status == BookingStatus.Booked && b.RemindedAt == null && s.Status == SessionStatus.Scheduled && s.StartsAt > now && s.StartsAt <= until
                select new { Booking = b, s.StartsAt }).ToListAsync(cancellationToken);
            bookings.ForEach(x => x.Booking.Remind(x.StartsAt, now));
            var appointments = await gymDb.Appointments
                .Where(a => a.Status == AppointmentStatus.Confirmed && a.RemindedAt == null && a.StartsAt > now && a.StartsAt <= until)
                .ToListAsync(cancellationToken);
            appointments.ForEach(a => a.Remind(now));
            await gymDb.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<bool> UseFacilityBookingAsync(Guid gymUserId, Guid serviceId, Guid locationId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var spaces = await db.Spaces.Where(s => s.ServiceId == serviceId && s.LocationId == locationId).Select(s => s.Id).ToListAsync(cancellationToken);
        var soon = at.AddMinutes(15);
        var booking = await db.FacilityBookings
            .Where(b => spaces.Contains(b.SpaceId) && b.GymUserId == gymUserId && b.StartsAt <= soon && b.EndsAt > at
                && (b.Status == FacilityBookingStatus.Booked || b.Status == FacilityBookingStatus.Attended))
            .OrderBy(b => b.StartsAt).FirstOrDefaultAsync(cancellationToken);
        if (booking is null)
        {
            return false;
        }

        booking.Attend(); // scanning again during the slot is fine
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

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
            // Facility bookings nobody used (#127): no-shows (no booking block, unlike classes).
            (await gymDb.FacilityBookings.Where(b => b.Status == FacilityBookingStatus.Booked && b.EndsAt <= now).ToListAsync(cancellationToken)).ForEach(b => b.MissIt());
            await gymDb.SaveChangesAsync(cancellationToken);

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

    public async Task CheckMinimumGroupSizesAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        foreach (var gym in await tenancy.GetAllGymsAsync(cancellationToken))
        {
            var rules = await tenancy.GetBookingRulesAsync(gym.Id, cancellationToken);
            var decideBefore = now.AddHours(rules.MinGroupDecisionHours);
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym.Id);
            var gymDb = scope.ServiceProvider.GetRequiredService<SchedulingDbContext>();
            var billing = scope.ServiceProvider.GetRequiredService<IBillingApi>();
            var due = await gymDb.ClassSessions
                .Where(s => s.Status == SessionStatus.Scheduled && s.MinCheckedAt == null && s.MinParticipants != null
                    && s.StartsAt > now && s.StartsAt <= decideBefore)
                .ToListAsync(cancellationToken);
            foreach (var session in due)
            {
                if (session.CheckMinimum(now))
                {
                    await ClassEndpoints.CancelWithBookingsAsync(gymDb, billing, session, MinimumNotReached, now, cancellationToken);
                }
                else
                {
                    await gymDb.SaveChangesAsync(cancellationToken);
                }
            }
        }
    }

    public async Task ExpireAppointmentRequestsAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        foreach (var gym in await tenancy.GetAllGymsAsync(cancellationToken))
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym.Id);
            var gymDb = scope.ServiceProvider.GetRequiredService<SchedulingDbContext>();
            var billing = scope.ServiceProvider.GetRequiredService<IBillingApi>();
            var due = await gymDb.Appointments.Where(a => a.Status == AppointmentStatus.Requested && a.RespondBy <= now).ToListAsync(cancellationToken);
            if (due.Count == 0)
            {
                continue;
            }

            due.ForEach(a => a.Expire(now));
            await gymDb.SaveChangesAsync(cancellationToken);
            foreach (var appointment in due)
            {
                await AppointmentEndpoints.RefundAsync(billing, appointment, now, cancellationToken);
            }
        }
    }

    /// <summary>Cancellation reason stored on classes the minimum check cancelled; the apps translate it.</summary>
    public const string MinimumNotReached = "MinimumNotReached";

    [LoggerMessage(Level = LogLevel.Warning, Message = "Class schedule {ScheduleId}: {Count} sessions skipped, their space is taken")]
    private static partial void LogClashes(ILogger logger, Guid scheduleId, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Class schedule {ScheduleId}: {Count} sessions created")]
    private static partial void LogCreated(ILogger logger, Guid scheduleId, int count);
}
