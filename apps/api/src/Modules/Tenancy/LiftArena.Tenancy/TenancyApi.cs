using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using LiftArena.Tenancy.Persistence;

namespace LiftArena.Tenancy;

/// <summary>Implements the public contract for other modules on top of Tenancy's own storage.</summary>
internal sealed class TenancyApi(TenancyDbContext db, IServiceScopeFactory scopes) : ITenancyApi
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

    public async Task<IReadOnlyList<GymSummary>> GetGymsWhereSoleOwnerAsync(Guid userId, CancellationToken cancellationToken)
    {
        var ownedGymIds = await OwnGymUsers.Of(db, userId)
            .Where(g => g.Status == GymUserStatus.Active && g.Roles.Any(r => r.Role == GymRole.Owner))
            .Select(g => g.GymId)
            .ToListAsync(cancellationToken);

        var soleOwner = new List<GymSummary>();
        foreach (var gymId in ownedGymIds)
        {
            // Other owners' rows are only visible with their gym selected, like in any request to that gym.
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
            var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();

            var owners = await gymDb.GymUsers.CountAsync(
                g => g.Status == GymUserStatus.Active && g.Roles.Any(r => r.Role == GymRole.Owner), cancellationToken);
            if (owners == 1 && await GetGymByIdAsync(gymId, cancellationToken) is { } gym)
            {
                soleOwner.Add(gym);
            }
        }

        return soleOwner;
    }
}
