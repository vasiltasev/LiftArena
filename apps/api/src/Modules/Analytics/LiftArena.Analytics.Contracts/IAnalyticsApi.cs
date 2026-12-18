namespace LiftArena.Analytics.Contracts;

/// <summary>What the host's jobs ask the Analytics module (#189).</summary>
public interface IAnalyticsApi
{
    /// <summary>Rebuilds today's and yesterday's numbers (in each gym's time zone) for every gym. Hourly; safe to repeat.</summary>
    Task RefreshAllAsync(CancellationToken cancellationToken);

    /// <summary>Rebuilds one gym's last <paramref name="days"/> local days, e.g. after demo data was written (#206).</summary>
    Task RebuildAsync(Guid gymId, int days, CancellationToken cancellationToken);
}
