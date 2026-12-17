using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.Tenancy.Contracts;
using LiftArena.Training.Contracts;
using LiftArena.Training.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Training;

internal sealed class TrainingApi(TrainingDbContext db, ITenancyApi tenancy, TimeProvider clock) : ITrainingApi
{
    /// <summary>An open workout is finished at the end of its day in the gym's time zone (or now, if that's earlier).</summary>
    public async Task<int> FinishWorkoutsOfPastDaysAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var open = await db.Workouts.Where(w => w.FinishedAt == null).ToListAsync(cancellationToken);
        var zones = new Dictionary<Guid, TimeZoneInfo>();
        var finished = 0;
        foreach (var workout in open)
        {
            if (!zones.TryGetValue(workout.TenantGymId, out var zone))
            {
                var gym = await tenancy.GetGymByIdAsync(workout.TenantGymId, cancellationToken);
                zone = zones[workout.TenantGymId] = TimeZoneInfo.FindSystemTimeZoneById(gym?.DefaultTimeZone ?? "Europe/Skopje");
            }

            var nextMidnight = workout.Date.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            var endOfDay = new DateTimeOffset(nextMidnight, zone.GetUtcOffset(nextMidnight)).ToUniversalTime();
            if (endOfDay <= now)
            {
                workout.Finish(endOfDay);
                finished++;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return finished;
    }
}

/// <summary>Account deleted (#183): training data is personal, so it goes with the account. Sets the person entered in someone else's workouts stay (that workout belongs to the other person).</summary>
internal sealed class DeleteTrainingData(TrainingDbContext db) : IDomainEventHandler<UserDeleted>
{
    public async Task HandleAsync(UserDeleted domainEvent, CancellationToken cancellationToken)
    {
        var userId = domainEvent.UserId;
        await db.Workouts.Where(w => w.UserId == userId).ExecuteDeleteAsync(cancellationToken); // exercises in it and sets cascade
        await db.Exercises.Where(e => e.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.BodyMeasurements.Where(m => m.UserId == userId).ExecuteDeleteAsync(cancellationToken);
    }
}
