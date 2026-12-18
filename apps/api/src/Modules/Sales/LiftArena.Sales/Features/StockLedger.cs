using LiftArena.Sales.Domain;
using LiftArena.Sales.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Sales.Features;

/// <summary>The stock ledger (#50): adds movements and tells the managers when a product drops to its threshold.</summary>
internal static class StockLedger
{
    public static Task<int> QuantityAsync(SalesDbContext db, Guid productId, Guid locationId, CancellationToken cancellationToken) =>
        db.StockMovements.Where(m => m.ProductId == productId && m.LocationId == locationId).SumAsync(m => m.Delta, cancellationToken);

    /// <summary>
    /// Adds a movement (saved by the caller's SaveChanges). Crossing the threshold downwards raises the low-stock event on
    /// the movement, so the notice is sent only if the movement is saved.
    /// </summary>
    public static async Task<StockMovement> AddAsync(SalesDbContext db, Product product, StockMovement movement, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var before = await QuantityAsync(db, product.Id, movement.LocationId, cancellationToken)
            + db.StockMovements.Local.Where(m => m.ProductId == product.Id && m.LocationId == movement.LocationId && db.Entry(m).State == EntityState.Added).Sum(m => m.Delta);
        var after = before + movement.Delta;
        if (product.LowStockThreshold is { } threshold && before > threshold && after <= threshold)
        {
            movement.LowStock(product.Name, after, now);
        }

        db.StockMovements.Add(movement);
        return movement;
    }
}
