namespace LiftArena.Tenancy.Contracts;

/// <summary>What other modules may ask Tenancy. They never read Tenancy's tables directly.</summary>
public interface ITenancyApi
{
    Task<GymSummary?> GetGymBySlugAsync(string slug, CancellationToken cancellationToken);

    Task<GymSummary?> GetGymByIdAsync(Guid gymId, CancellationToken cancellationToken);

    /// <summary>
    /// Gyms where this user is the only active Owner (deleting the account would leave them without one). Called in the
    /// user's own request: their gyms are read through the "own rows" policy, each gym's owners with that gym selected.
    /// </summary>
    Task<IReadOnlyList<GymSummary>> GetGymsWhereSoleOwnerAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The gym's look for emails: name, primary colour and public logo address. Null if the gym doesn't exist.</summary>
    Task<GymBrandingSummary?> GetBrandingAsync(Guid gymId, CancellationToken cancellationToken);
}

public sealed record GymSummary(Guid Id, string Slug, string Name, GymStatus Status);

/// <param name="LogoUrl">Permanent public address (emails embed it), or null.</param>
public sealed record GymBrandingSummary(string Name, string PrimaryColor, Uri? LogoUrl);

/// <summary>Lifecycle of a gym (tenant). Stored and sent as strings.</summary>
public enum GymStatus
{
    Trial,
    Active,
    PastDue,
    Suspended,
    Cancelled,
}
