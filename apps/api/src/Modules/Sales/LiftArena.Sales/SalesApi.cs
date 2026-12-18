using LiftArena.Sales.Contracts;
using LiftArena.Sales.Domain;
using LiftArena.Sales.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Sales;

internal sealed class SalesApi(SalesDbContext db) : ISalesApi
{
    public async Task<IReadOnlyList<LocationRevenue>> GetDayRevenueAsync(DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken)
    {
        var sold = await db.Sales.AsNoTracking().Where(s => s.CreatedAt >= start && s.CreatedAt < end)
            .Select(s => new { s.LocationId, s.Total.Amount }).ToListAsync(cancellationToken);
        var refunded = await db.Sales.AsNoTracking().Where(s => s.Status == SaleStatus.Refunded && s.RefundedAt >= start && s.RefundedAt < end)
            .Select(s => new { s.LocationId, Amount = -s.Total.Amount }).ToListAsync(cancellationToken);
        return [.. sold.Concat(refunded).GroupBy(x => x.LocationId).Select(g => new LocationRevenue(g.Key, g.Sum(x => x.Amount)))];
    }
}
