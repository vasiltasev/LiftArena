using LiftArena.CheckIn.Contracts;
using LiftArena.CheckIn.Domain;
using LiftArena.CheckIn.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.CheckIn;

internal sealed class CheckInApi(CheckInDbContext db, ITenantContext tenant, ITenancyApi tenancy, IServiceScopeFactory scopes, TimeProvider clock) : ICheckInApi
{
    public async Task<IReadOnlyList<HourlyCheckIns>> GetHourlyCheckInsAsync(DateTimeOffset start, DateTimeOffset end, string timeZone, CancellationToken cancellationToken)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone);
        var rows = await db.CheckIns.AsNoTracking()
            .Where(c => c.Result == CheckInResult.Allowed && !c.IsReentry && c.CheckedInAt >= start && c.CheckedInAt < end)
            .Select(c => new { c.LocationId, c.CheckedInAt }).ToListAsync(cancellationToken);
        return [.. rows.GroupBy(r => (r.LocationId, TimeZoneInfo.ConvertTime(r.CheckedInAt, zone).Hour))
            .Select(g => new HourlyCheckIns(g.Key.LocationId, g.Key.Hour, g.Count()))];
    }

    public async Task<IReadOnlyList<Guid>> CheckedInForSinceAsync(
        IReadOnlyCollection<Guid> gymUserIds, IReadOnlyCollection<Guid> serviceIds, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var ids = gymUserIds.ToList();
        var services = serviceIds.ToList();
        return await db.CheckIns.AsNoTracking()
            .Where(c => c.GymUserId != null && ids.Contains(c.GymUserId.Value) && c.ServiceId != null && services.Contains(c.ServiceId.Value)
                && c.Result == CheckInResult.Allowed && c.CheckedInAt >= since)
            .Select(c => c.GymUserId!.Value).Distinct().ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> NotCheckedInSinceAsync(IReadOnlyCollection<Guid> gymUserIds, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var ids = gymUserIds.ToList();
        var active = await db.CheckIns.AsNoTracking()
            .Where(c => c.GymUserId != null && ids.Contains(c.GymUserId.Value) && c.Result == CheckInResult.Allowed && c.CheckedInAt >= since)
            .Select(c => c.GymUserId!.Value).Distinct().ToListAsync(cancellationToken);
        return [.. ids.Except(active)];
    }

    public async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetPeopleInAsync(IReadOnlyCollection<Guid> gymUserIds, CancellationToken cancellationToken)
    {
        if (gymUserIds.Count == 0)
        {
            return new Dictionary<Guid, DateTimeOffset>();
        }

        var minutes = await tenancy.GetAutoCheckoutMinutesAsync(tenant.GymId!.Value, cancellationToken);
        var since = clock.GetUtcNow().AddMinutes(-minutes);
        var ids = gymUserIds.ToArray();
        var rows = await db.CheckIns.AsNoTracking()
            .Where(c => c.GymUserId != null && ids.Contains(c.GymUserId.Value) && c.Result == CheckInResult.Allowed && c.CheckedInAt >= since)
            .GroupBy(c => c.GymUserId!.Value)
            .Select(g => new { Id = g.Key, Last = g.Max(c => c.CheckedInAt) })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Id, r => r.Last);
    }

    public async Task<KioskIdentity?> ValidateKioskTokenAsync(string token, CancellationToken cancellationToken)
    {
        if (CheckInDevice.ParseToken(token) is not { } parts)
        {
            return null;
        }

        // The gym comes from the token first, so row-level security applies to the device lookup (like the kiosk filter).
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(parts.GymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<CheckInDbContext>();
        var device = await gymDb.Devices.AsNoTracking().FirstOrDefaultAsync(d => d.Id == parts.DeviceId, cancellationToken);
        return device is not null && device.Accepts(parts.Secret) ? new KioskIdentity(parts.GymId, device.LocationId) : null;
    }
}
