namespace LiftArena.Tenancy.Contracts;

/// <summary>What other modules may ask Tenancy. They never read Tenancy's tables directly.</summary>
public interface ITenancyApi
{
    Task<GymSummary?> GetGymBySlugAsync(string slug, CancellationToken cancellationToken);

    Task<GymSummary?> GetGymByIdAsync(Guid gymId, CancellationToken cancellationToken);
}

public sealed record GymSummary(Guid Id, string Slug, string Name, GymStatus Status);

/// <summary>Lifecycle of a gym (tenant). Stored and sent as strings.</summary>
public enum GymStatus
{
    Trial,
    Active,
    PastDue,
    Suspended,
    Cancelled,
}
