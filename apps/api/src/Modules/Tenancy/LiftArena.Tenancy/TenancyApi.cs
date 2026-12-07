using LiftArena.Tenancy.Contracts;
using LiftArena.Tenancy.Persistence;

namespace LiftArena.Tenancy;

/// <summary>Implements the public contract for other modules on top of Tenancy's own storage.</summary>
internal sealed class TenancyApi(IGymStore gyms) : ITenancyApi
{
    public async Task<GymSummary?> GetGymBySlugAsync(string slug, CancellationToken cancellationToken)
    {
        var gym = await gyms.FindBySlugAsync(slug, cancellationToken);
        return gym is null ? null : new GymSummary(gym.Id, gym.Slug, gym.Name, gym.Status);
    }
}
