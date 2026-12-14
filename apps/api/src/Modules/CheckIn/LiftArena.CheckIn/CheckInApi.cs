using LiftArena.CheckIn.Contracts;
using LiftArena.CheckIn.Domain;
using LiftArena.CheckIn.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.CheckIn;

internal sealed class CheckInApi(CheckInDbContext db, ITenantContext tenant, ITenancyApi tenancy, TimeProvider clock) : ICheckInApi
{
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
}
