namespace LiftArena.Waivers.Contracts;

/// <summary>What other modules may ask Waivers (check-in, the desk). They never read Waivers' tables.</summary>
public interface IWaiversApi
{
    /// <summary>
    /// Whether this person may enter as far as the waiver is concerned: true if they signed the current version (or an
    /// older one that the gym didn't ask to re-sign), or if the gym has no published waiver. Call inside the gym's request.
    /// </summary>
    Task<bool> HasSignedAsync(Guid gymId, Guid gymUserId, CancellationToken cancellationToken);

    /// <summary>Whether the gym published a waiver (the onboarding checklist's waiver step).</summary>
    Task<bool> HasPublishedAsync(Guid gymId, CancellationToken cancellationToken);
}
