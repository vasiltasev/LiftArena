namespace LiftArena.CheckIn.Contracts;

/// <summary>What other modules may ask the CheckIn module.</summary>
public interface ICheckInApi
{
    /// <summary>
    /// Which of these people are in the gym now (#128, a trainer's "My members"): let in within the gym's
    /// AutoCheckoutMinutes (there's no check-out, ADR 0006), with their latest entry. Current gym from the request.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetPeopleInAsync(IReadOnlyCollection<Guid> gymUserIds, CancellationToken cancellationToken);

    /// <summary>A kiosk's device token (#169: kiosks join their location's live front desk feed): its gym and location, or null.</summary>
    Task<KioskIdentity?> ValidateKioskTokenAsync(string token, CancellationToken cancellationToken);
}

public sealed record KioskIdentity(Guid GymId, Guid LocationId);
