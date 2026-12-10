using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;

namespace LiftArena.Tenancy.Features.TenantResolution;

/// <summary>
/// Short cache of "who is what at which gym" for the tenant filter (one lookup per person and gym every 30 seconds
/// instead of on every request). Invalidated whenever Tenancy saves a change to a gym, its people, roles or staff
/// locations (see <see cref="Persistence.TenancyDbContext"/>), so suspending someone or removing a role takes effect on
/// the next request. Memory cannot drop "all keys of gym X", so each gym has a generation number that is part of the
/// key: bumping it makes every cached entry of that gym unreachable (they expire on their own).
/// With several API instances, only the instance that made the change is invalidated at once; the others catch up
/// within <see cref="Duration"/> (a shared cache or a pub/sub message would close that gap when it matters).
/// </summary>
internal sealed class TenantAccessCache(IMemoryCache cache)
{
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<Guid, long> _generations = new();

    public bool TryGet(Guid gymId, Guid userId, out GymAccess? access) => cache.TryGetValue(Key(gymId, userId), out access);

    public void Set(Guid gymId, Guid userId, GymAccess access) => cache.Set(Key(gymId, userId), access, Duration);

    public void InvalidateGym(Guid gymId) => _generations.AddOrUpdate(gymId, 1, (_, generation) => generation + 1);

    private string Key(Guid gymId, Guid userId) =>
        $"tenancy:access:{gymId}:{_generations.GetValueOrDefault(gymId)}:{userId}";
}

/// <summary>What the tenant filter needs about the caller and the gym; gym state is kept raw and judged per request.</summary>
internal sealed record GymAccess(
    Guid GymUserId,
    Domain.GymUserStatus MembershipStatus,
    List<SharedKernel.Tenancy.GymRole> Roles,
    List<Guid> LocationIds,
    Contracts.GymStatus GymStatus,
    DateTimeOffset? TrialEndsAt,
    DateTimeOffset? PaidUntil);
