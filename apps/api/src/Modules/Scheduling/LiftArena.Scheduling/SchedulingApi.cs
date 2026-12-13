using LiftArena.Scheduling.Contracts;
using LiftArena.Scheduling.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Scheduling;

internal sealed class SchedulingApi(SchedulingDbContext db) : ISchedulingApi
{
    public async Task<bool> IsServiceInUseAsync(Guid serviceId, CancellationToken cancellationToken) =>
        await db.ClassTypes.AnyAsync(t => t.IsActive && t.ServiceId == serviceId, cancellationToken)
        || await db.Spaces.AnyAsync(s => s.IsActive && s.ServiceId == serviceId, cancellationToken);
}
