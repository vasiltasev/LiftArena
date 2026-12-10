using LiftArena.SharedKernel.Storage;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using LiftArena.Tenancy.Persistence;

namespace LiftArena.Tenancy;

/// <summary>Implements the public contract for other modules on top of Tenancy's own storage.</summary>
internal sealed class TenancyApi(TenancyDbContext db, IServiceScopeFactory scopes, IFileStorage files, TimeProvider clock) : ITenancyApi
{
    public async Task<GymSummary?> GetGymBySlugAsync(string slug, CancellationToken cancellationToken)
    {
        // Project straight to the DTO: only the needed columns are read, and nothing is tracked.
        return await db.Gyms
            .Where(g => g.Slug == slug)
            .Select(g => new GymSummary(g.Id, g.Slug, g.Name, g.Status, g.Currency, g.DefaultLanguage, g.DefaultTimeZone))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<GymSummary?> GetGymByIdAsync(Guid gymId, CancellationToken cancellationToken) =>
        await db.Gyms
            .Where(g => g.Id == gymId)
            .Select(g => new GymSummary(g.Id, g.Slug, g.Name, g.Status, g.Currency, g.DefaultLanguage, g.DefaultTimeZone))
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

    public async Task<GymUserSummary?> GetGymUserAsync(Guid gymId, Guid gymUserId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var gymUser = await gymDb.GymUsers.AsNoTracking().Include(g => g.Roles).FirstOrDefaultAsync(g => g.Id == gymUserId, cancellationToken);
        return gymUser is null
            ? null
            : new GymUserSummary(gymUser.Id, gymUser.UserId, gymUser.Status.ToString(), [.. gymUser.Roles.Select(r => r.Role.ToString())]);
    }

    public async Task<IReadOnlyList<GymUserSummary>> GetGymUsersAsync(Guid gymId, IReadOnlyCollection<Guid> gymUserIds, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var ids = gymUserIds.ToArray();
        var gymUsers = await gymDb.GymUsers.AsNoTracking().Include(g => g.Roles).Where(g => ids.Contains(g.Id)).ToListAsync(cancellationToken);
        return [.. gymUsers.Select(g => new GymUserSummary(g.Id, g.UserId, g.Status.ToString(), [.. g.Roles.Select(r => r.Role.ToString())]))];
    }

    public async Task<IReadOnlyList<TrainerSummary>> GetTrainersAsync(Guid gymId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var trainers = await gymDb.GymUsers.AsNoTracking()
            .Where(g => g.Status == GymUserStatus.Active && g.Roles.Any(r => r.Role == GymRole.Trainer))
            .Select(g => new { g.Id, g.UserId }).ToListAsync(cancellationToken);
        var ids = trainers.Select(t => t.Id).ToList();
        var limits = await gymDb.StaffProfiles.AsNoTracking().Where(p => ids.Contains(p.GymUserId))
            .ToDictionaryAsync(p => p.GymUserId, p => p.MaxSemiPersonalClients, cancellationToken);
        return [.. trainers.Select(t => new TrainerSummary(t.Id, t.UserId, limits.GetValueOrDefault(t.Id, StaffProfile.DefaultMaxSemiPersonalClients)))];
    }

    public async Task<string?> GetLocationTimeZoneAsync(Guid gymId, Guid locationId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        return await gymDb.Locations.Where(l => l.Id == locationId).Select(l => l.TimeZone).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<int> GetAutoCheckoutMinutesAsync(Guid gymId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var saved = await gymDb.Settings.Select(s => (int?)s.AutoCheckoutMinutes).FirstOrDefaultAsync(cancellationToken);
        return saved ?? GymSettings.Defaults(gymId).AutoCheckoutMinutes;
    }

    public async Task<int> GetPaymentGracePeriodDaysAsync(Guid gymId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var saved = await gymDb.Settings.Select(s => (int?)s.PaymentGracePeriodDays).FirstOrDefaultAsync(cancellationToken);
        return saved ?? GymSettings.Defaults(gymId).PaymentGracePeriodDays;
    }

    public async Task<Guid?> GetPublicGymIdAsync(string slug, CancellationToken cancellationToken)
    {
        var gym = await db.Gyms.AsNoTracking().FirstOrDefaultAsync(g => g.Slug == slug, cancellationToken);
        return gym is not null && gym.IsPubliclyVisible(clock.GetUtcNow()) ? gym.Id : null;
    }

    public async Task<IReadOnlyList<Guid>> GetActiveLocationIdsAsync(Guid gymId, CancellationToken cancellationToken)
    {
        // Locations are tenant data under RLS: read them with this gym selected, whatever the caller's context is.
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        return await gymDb.Locations.Where(l => l.IsActive).Select(l => l.Id).ToListAsync(cancellationToken);
    }

    public async Task<GymBrandingSummary?> GetBrandingAsync(Guid gymId, CancellationToken cancellationToken)
    {
        if (await GetGymByIdAsync(gymId, cancellationToken) is not { } gym)
        {
            return null;
        }

        // Branding is tenant data under RLS, and callers (email handlers) may run for another gym or none: read it in
        // a scope with this gym selected.
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var branding = await gymDb.Brandings.AsNoTracking().FirstOrDefaultAsync(cancellationToken) ?? GymBranding.Default(gymId);
        var logo = branding.LogoBlob is null ? null : files.PublicUrl(FileContainers.Branding, branding.LogoBlob);
        return new GymBrandingSummary(gym.Name, branding.PrimaryColor, logo);
    }
}
