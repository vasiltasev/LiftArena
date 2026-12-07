using System.Collections.Concurrent;
using LiftArena.Tenancy.Domain;

namespace LiftArena.Tenancy.Persistence;

internal interface IGymStore
{
    Task<Gym?> FindBySlugAsync(string slug, CancellationToken cancellationToken);
}

/// <summary>
/// Temporary store with two demo gyms so the module works end to end before the database exists.
/// Replaced by <c>TenancyDbContext</c> (EF Core, schema <c>tenancy</c>) in #8; handlers don't change.
/// </summary>
internal sealed class InMemoryGymStore : IGymStore
{
    private readonly ConcurrentDictionary<string, Gym> _gymsBySlug = new(StringComparer.Ordinal);

    public InMemoryGymStore(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var now = clock.GetUtcNow();

        var ironPeak = Gym.StartTrial("iron-peak", "Iron Peak", "Strength and conditioning in the center of Skopje", now);
        ironPeak.Activate();
        var zenFlow = Gym.StartTrial("zen-flow", "Zen Flow", "Yoga, pilates and strength in Karposh", now);

        foreach (var gym in new[] { ironPeak, zenFlow })
        {
            _gymsBySlug[gym.Slug] = gym;
        }
    }

    public Task<Gym?> FindBySlugAsync(string slug, CancellationToken cancellationToken) =>
        Task.FromResult(_gymsBySlug.GetValueOrDefault(slug));
}
