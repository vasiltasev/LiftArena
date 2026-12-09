using LiftArena.Waivers.Contracts;
using LiftArena.Waivers.Domain;
using LiftArena.Waivers.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Waivers;

internal sealed class WaiversApi(WaiversDbContext db) : IWaiversApi
{
    public Task<bool> HasPublishedAsync(Guid gymId, CancellationToken cancellationToken) =>
        db.Templates.AnyAsync(t => t.GymId == gymId && t.PublishedAt != null, cancellationToken);

    public async Task<bool> HasSignedAsync(Guid gymId, Guid gymUserId, CancellationToken cancellationToken)
    {
        var published = await db.Templates.AsNoTracking().Where(t => t.GymId == gymId && t.PublishedAt != null).ToListAsync(cancellationToken);
        var latest = await db.Signatures.AsNoTracking().Where(s => s.GymUserId == gymUserId).MaxAsync(s => (int?)s.Version, cancellationToken);
        return WaiverRules.Covers(published, latest);
    }
}
