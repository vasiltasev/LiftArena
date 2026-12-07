using LiftArena.SharedKernel.Persistence;
using LiftArena.Tenancy.Domain;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Tenancy.Persistence;

/// <summary>Two demo gyms for local development (only when the table is empty). Full demo data comes in Phase 5.</summary>
internal sealed class TenancyDevelopmentSeeder(TenancyDbContext db, TimeProvider clock) : IDevelopmentSeeder
{
    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        if (await db.Gyms.AnyAsync(cancellationToken))
        {
            return;
        }

        var now = clock.GetUtcNow();
        var ironPeak = Gym.StartTrial("iron-peak", "Iron Peak", "Strength and conditioning in the center of Skopje", now);
        ironPeak.Activate();
        var zenFlow = Gym.StartTrial("zen-flow", "Zen Flow", "Yoga, pilates and strength in Karposh", now);

        db.Gyms.AddRange(ironPeak, zenFlow);
        await db.SaveChangesAsync(cancellationToken);
    }
}
