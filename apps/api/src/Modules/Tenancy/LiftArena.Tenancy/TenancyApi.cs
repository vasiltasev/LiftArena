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

    public Task<int> CountNewMembersAsync(DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken) =>
        db.GymUsers.AsNoTracking().CountAsync(g => g.JoinedAt >= start && g.JoinedAt < end && g.Roles.Any(r => r.Role == GymRole.Member), cancellationToken);

    public async Task<IReadOnlyList<Guid>> GetAudienceAsync(TenancyAudience filter, CancellationToken cancellationToken)
    {
        // Parameterized LINQ only: every part of the filter is a WHERE with bound values, never concatenated SQL.
        var query = db.GymUsers.AsNoTracking().Where(g => g.Status == GymUserStatus.Active);
        if (filter.Roles is { Count: > 0 } roleNames)
        {
            var roles = roleNames.Select(r => Enum.Parse<GymRole>(r)).ToList();
            query = query.Where(g => g.Roles.Any(r => roles.Contains(r.Role)));
        }

        if (filter.LocationIds is { Count: > 0 } locations)
        {
            var ids = locations.ToList();
            query = query.Where(g => (g.HomeLocationId != null && ids.Contains(g.HomeLocationId.Value)) || g.Locations.Any(l => ids.Contains(l.LocationId)));
        }

        if (filter.JoinedSince is { } since)
        {
            query = query.Where(g => g.JoinedAt >= since);
        }

        if (filter.People is { Count: > 0 } people)
        {
            var ids = people.ToList();
            query = query.Where(g => ids.Contains(g.Id));
        }

        return await query.Select(g => g.Id).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<GymUserSummary>> GetTrainersAndSpecialistsAsync(Guid gymId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var people = await gymDb.GymUsers.AsNoTracking().Include(g => g.Roles)
            .Where(g => g.Status == GymUserStatus.Active && g.Roles.Any(r => r.Role == GymRole.Trainer || r.Role == GymRole.Specialist))
            .ToListAsync(cancellationToken);
        return [.. people.Select(g => new GymUserSummary(g.Id, g.UserId, g.Status.ToString(), [.. g.Roles.Select(r => r.Role.ToString())]))];
    }

    public async Task<IReadOnlyList<Guid>?> GetStaffLocationIdsAsync(Guid gymId, Guid gymUserId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var member = await gymDb.GymUsers.AsNoTracking().Include(g => g.Roles).Include(g => g.Locations)
            .FirstOrDefaultAsync(g => g.Id == gymUserId && g.Status == GymUserStatus.Active && g.Roles.Any(r => r.Role != GymRole.Member), cancellationToken);
        if (member is null)
        {
            return null;
        }

        var open = await gymDb.Locations.AsNoTracking().Where(l => l.IsActive).Select(l => l.Id).ToListAsync(cancellationToken);
        return member.HasRole(GymRole.Owner) ? open : [.. member.Locations.Select(l => l.LocationId).Where(open.Contains)];
    }

    public async Task<IReadOnlyList<StaffProfileSummary>> GetStaffProfilesAsync(Guid gymId, IReadOnlyCollection<Guid> gymUserIds, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var ids = gymUserIds.ToArray();
        var staff = await gymDb.GymUsers.AsNoTracking()
            .Where(g => ids.Contains(g.Id) && g.Status == GymUserStatus.Active && g.Roles.Any(r => r.Role != GymRole.Member))
            .Select(g => new { g.Id, g.UserId }).ToListAsync(cancellationToken);
        var profiles = await gymDb.StaffProfiles.AsNoTracking().Where(p => ids.Contains(p.GymUserId)).ToDictionaryAsync(p => p.GymUserId, cancellationToken);
        return [.. staff.Select(s => profiles.TryGetValue(s.Id, out var p)
            ? new StaffProfileSummary(s.Id, s.UserId, p.Bio, p.Specialties, p.IsBookable)
            : new StaffProfileSummary(s.Id, s.UserId, null, [], true))];
    }

    public async Task<GymUserSummary?> FindGymUserAsync(Guid gymId, Guid userId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var g = await gymDb.GymUsers.AsNoTracking().Include(x => x.Roles).FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);
        return g is null ? null : new GymUserSummary(g.Id, g.UserId, g.Status.ToString(), [.. g.Roles.Select(r => r.Role.ToString())]);
    }

    public async Task<bool> ShowsOccupancyToMembersAsync(Guid gymId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        return (await gymDb.Settings.AsNoTracking().FirstOrDefaultAsync(cancellationToken) ?? GymSettings.Defaults(gymId)).ShowOccupancyToMembers;
    }

    public async Task<IReadOnlyList<Guid>> GetOwnerGymUserIdsAsync(Guid gymId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        return await gymDb.GymUsers.AsNoTracking()
            .Where(g => g.Status == GymUserStatus.Active && g.Roles.Any(r => r.Role == GymRole.Owner))
            .Select(g => g.Id).ToListAsync(cancellationToken);
    }

    public async Task SetPlatformStatusAsync(Guid gymId, PlatformStatus status, DateTimeOffset? paidUntil, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var gym = await gymDb.Gyms.SingleAsync(g => g.Id == gymId, cancellationToken);
        switch (status)
        {
            case PlatformStatus.Active:
                gym.Activate(paidUntil);
                break;
            case PlatformStatus.PastDue:
                gym.MarkPastDue(clock.GetUtcNow());
                break;
            default:
                gym.CancelSubscription();
                break;
        }

        await gymDb.SaveChangesAsync(cancellationToken); // also drops the gym's access cache: read-only applies at once
    }

    public async Task<GymUsage> GetUsageAsync(Guid gymId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        return new GymUsage(
            await gymDb.Locations.CountAsync(l => l.IsActive, cancellationToken),
            await PlanLimits.ActiveMembersAsync(gymDb, cancellationToken));
    }

    public async Task<GymAdminSummary?> GetGymStatusAsync(Guid gymId, CancellationToken cancellationToken) =>
        await db.Gyms.AsNoTracking().Where(g => g.Id == gymId)
            .Select(g => new GymAdminSummary(g.Id, g.Slug, g.Name, g.Status, g.TrialEndsAt, g.PaidUntil, g.CreatedAt))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<GymAdminSummary>> GetAllGymsAsync(CancellationToken cancellationToken) =>
        await db.Gyms.AsNoTracking().OrderByDescending(g => g.CreatedAt)
            .Select(g => new GymAdminSummary(g.Id, g.Slug, g.Name, g.Status, g.TrialEndsAt, g.PaidUntil, g.CreatedAt))
            .ToListAsync(cancellationToken);

    public async Task RunDailyTrialChecksAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var trials = await db.Gyms.AsNoTracking().Where(g => g.Status == GymStatus.Trial).Select(g => g.Id).ToListAsync(cancellationToken);
        foreach (var gymId in trials)
        {
            // One scope per gym with the gym selected: the reminder event is stored with this gym as its tenant, so the
            // email handler can read the gym's owners under row-level security.
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
            var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
            var gym = await gymDb.Gyms.SingleAsync(g => g.Id == gymId, cancellationToken);
            var left = gym.TrialEndsAt - now;
            if (left is not { } remaining)
            {
                continue;
            }

            if (remaining <= TimeSpan.Zero)
            {
                gym.Suspend(); // read-only since the trial ended; the status now says so too
            }
            else
            {
                var daysLeft = (int)Math.Ceiling(remaining.TotalDays);
                if (daysLeft is not (4 or 1) || !gym.RemindTrialEnding(daysLeft, now))
                {
                    continue;
                }
            }

            await gymDb.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<string?> GetLocationNameAsync(Guid gymId, Guid locationId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        return await gymDb.Locations.Where(l => l.Id == locationId).Select(l => l.Name).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<string?> GetLocationTimeZoneAsync(Guid gymId, Guid locationId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        return await gymDb.Locations.Where(l => l.Id == locationId).Select(l => l.TimeZone).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<OpeningHoursDto>> GetOpeningHoursAsync(Guid gymId, Guid locationId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var location = await gymDb.Locations.AsNoTracking().Include(l => l.Hours).FirstOrDefaultAsync(l => l.Id == locationId, cancellationToken);
        return location is null
            ? []
            : [.. location.Hours.Select(h => new OpeningHoursDto(Enum.Parse<DayOfWeek>(h.DayOfWeek.ToString()), h.OpensTimeLocal, h.ClosesTimeLocal))];
    }

    public async Task<int> GetAutoCheckoutMinutesAsync(Guid gymId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var saved = await gymDb.Settings.Select(s => (int?)s.AutoCheckoutMinutes).FirstOrDefaultAsync(cancellationToken);
        return saved ?? GymSettings.Defaults(gymId).AutoCheckoutMinutes;
    }

    public async Task<BookingRules> GetBookingRulesAsync(Guid gymId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var s = await gymDb.Settings.AsNoTracking().FirstOrDefaultAsync(cancellationToken) ?? GymSettings.Defaults(gymId);
        return new BookingRules(
            s.BookingOpensDaysBefore, s.BookingClosesMinutesBefore, s.CancellationCutoffHours, s.WaitlistPromotionCutoffHours,
            s.MinGroupDecisionHours, s.NoShowLimit, s.NoShowWindowDays, s.NoShowBlockDays, s.LateCancelCountsAsNoShow, s.AppointmentApprovalTimeoutHours);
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
