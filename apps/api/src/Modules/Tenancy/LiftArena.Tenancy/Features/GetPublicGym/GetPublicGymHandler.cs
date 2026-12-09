using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Storage;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Tenancy.Features.GetPublicGym;

/// <summary>
/// A plain class with one method per use case (no MediatR): easy to read, easy to test, dependencies visible in the
/// constructor. <see cref="TimeProvider"/> is injected instead of using DateTime.UtcNow, so tests can fix the time.
/// </summary>
internal sealed class GetPublicGymHandler(TenancyDbContext db, TenantContext tenant, IFileStorage files, TimeProvider clock)
{
    public async Task<Result<PublicGymResponse>> HandleAsync(GetPublicGymRequest request, CancellationToken cancellationToken)
    {
        // Read-only query: AsNoTracking skips change tracking. The visibility rule stays in the entity (IsPubliclyVisible).
        var gym = await db.Gyms.AsNoTracking().FirstOrDefaultAsync(g => g.Slug == request.Slug, cancellationToken);
        if (gym is null || !gym.IsPubliclyVisible(clock.GetUtcNow()))
        {
            return TenancyErrors.GymNotFound;
        }

        // Branding is tenant data (row-level security): select the gym, as the tenant filter does, before reading it.
        tenant.SelectGym(gym.Id);
        var branding = await db.Brandings.AsNoTracking().FirstOrDefaultAsync(cancellationToken) ?? GymBranding.Default(gym.Id);

        var locations = await db.Locations.AsNoTracking().Include(l => l.Hours).Where(l => l.IsActive).OrderBy(l => l.Name).ToListAsync(cancellationToken);
        return new PublicGymResponse(
            gym.Id, gym.Slug, gym.Name, gym.Tagline, gym.Status, BrandingResponse.From(branding, files),
            [.. locations.Select(l => LocationResponse.From(l)).Select(l => new PublicLocationResponse(l.Id, l.Name, l.Address, l.City, l.TimeZone, l.Hours))]);
    }
}
