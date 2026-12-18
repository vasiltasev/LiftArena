namespace LiftArena.Sales.Contracts;

/// <summary>What other modules may ask the Sales module.</summary>
public interface ISalesApi
{
    /// <summary>Analytics (#189): product revenue in [start, end) per location (sales minus refunds of that day), minor units.</summary>
    Task<IReadOnlyList<LocationRevenue>> GetDayRevenueAsync(DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken);
}

public sealed record LocationRevenue(Guid LocationId, long Amount);
