using LiftArena.Tenancy.Contracts;
using Microsoft.EntityFrameworkCore;
using LiftArena.Tenancy.Persistence;

namespace LiftArena.Tenancy;

/// <summary>Implements the public contract for other modules on top of Tenancy's own storage.</summary>
internal sealed class TenancyApi(TenancyDbContext db) : ITenancyApi
{
    public async Task<GymSummary?> GetGymBySlugAsync(string slug, CancellationToken cancellationToken)
    {
        // Project straight to the DTO: only the needed columns are read, and nothing is tracked.
        return await db.Gyms
            .Where(g => g.Slug == slug)
            .Select(g => new GymSummary(g.Id, g.Slug, g.Name, g.Status))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<GymSummary?> GetGymByIdAsync(Guid gymId, CancellationToken cancellationToken) =>
        await db.Gyms
            .Where(g => g.Id == gymId)
            .Select(g => new GymSummary(g.Id, g.Slug, g.Name, g.Status))
            .FirstOrDefaultAsync(cancellationToken);
}
