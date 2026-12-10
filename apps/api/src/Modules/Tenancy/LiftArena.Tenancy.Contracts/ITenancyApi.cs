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

    /// <summary>The gym's ID if its public page is visible (operating), else null, e.g. for its public offers.</summary>
    Task<Guid?> GetPublicGymIdAsync(string slug, CancellationToken cancellationToken);

    /// <summary>A location's IANA time zone (allowance periods are calendar days / weeks / months there), or null if unknown.</summary>
    Task<string?> GetLocationTimeZoneAsync(Guid gymId, Guid locationId, CancellationToken cancellationToken);

    /// <summary>Days a member with an overdue payment may still use the gym (GymSettings; defaults if never saved).</summary>
    Task<int> GetPaymentGracePeriodDaysAsync(Guid gymId, CancellationToken cancellationToken);

    /// <summary>How long a check-in counts as "in the gym" (occupancy, GymSettings.AutoCheckoutMinutes).</summary>
    Task<int> GetAutoCheckoutMinutesAsync(Guid gymId, CancellationToken cancellationToken);

    /// <summary>One person's presence at the gym (who they are, whether they may use it), or null if not part of it.</summary>
    Task<GymUserSummary?> GetGymUserAsync(Guid gymId, Guid gymUserId, CancellationToken cancellationToken);

    /// <summary>Several presences at once (e.g. names in the payments list); unknown IDs are left out.</summary>
    Task<IReadOnlyList<GymUserSummary>> GetGymUsersAsync(Guid gymId, IReadOnlyCollection<Guid> gymUserIds, CancellationToken cancellationToken);

    /// <summary>IDs of the gym's open locations (e.g. to check the locations an offer is limited to).</summary>
    Task<IReadOnlyList<Guid>> GetActiveLocationIdsAsync(Guid gymId, CancellationToken cancellationToken);

    /// <summary>The gym's look for emails: name, primary colour and public logo address. Null if the gym doesn't exist.</summary>
    Task<GymBrandingSummary?> GetBrandingAsync(Guid gymId, CancellationToken cancellationToken);

    /// <summary>The gym's active trainers and how many semi-personal members each takes on (#37).</summary>
    Task<IReadOnlyList<TrainerSummary>> GetTrainersAsync(Guid gymId, CancellationToken cancellationToken);
}

/// <param name="MaxSemiPersonalClients">The trainer's limit of semi-personal members at a time (staff profile, default 15).</param>
public sealed record TrainerSummary(Guid GymUserId, Guid UserId, int MaxSemiPersonalClients);

/// <param name="Currency">ISO 4217: every price at this gym is in it.</param>
/// <param name="DefaultLanguage">"mk" or "en", e.g. for names in the starter template.</param>
/// <param name="DefaultTimeZone">IANA zone of the gym (each location also has its own).</param>
/// <param name="Status">"Active", "Suspended" or "Left".</param>
public sealed record GymUserSummary(Guid Id, Guid UserId, string Status, IReadOnlyList<string> Roles);

public sealed record GymSummary(Guid Id, string Slug, string Name, GymStatus Status, string Currency, string DefaultLanguage, string DefaultTimeZone);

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
