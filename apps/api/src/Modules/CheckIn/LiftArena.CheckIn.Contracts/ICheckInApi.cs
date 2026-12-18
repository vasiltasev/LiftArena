namespace LiftArena.CheckIn.Contracts;

/// <summary>What other modules may ask the CheckIn module.</summary>
public interface ICheckInApi
{
    /// <summary>
    /// Which of these people are in the gym now (#128, a trainer's "My members"): let in within the gym's
    /// AutoCheckoutMinutes (there's no check-out, ADR 0006), with their latest entry. Current gym from the request.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetPeopleInAsync(IReadOnlyCollection<Guid> gymUserIds, CancellationToken cancellationToken);

    /// <summary>Announcements (#187): which of these people haven't been let in since <paramref name="since"/> (inactive).</summary>
    /// <summary>Announcements (#187): which of these people were let in for one of these services (gym entry, a facility door) since then.</summary>
    Task<IReadOnlyList<Guid>> CheckedInForSinceAsync(IReadOnlyCollection<Guid> gymUserIds, IReadOnlyCollection<Guid> serviceIds, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>Analytics (#189): entries let in per location and local hour (0–23) in [start, end), gym entries only.</summary>
    Task<IReadOnlyList<HourlyCheckIns>> GetHourlyCheckInsAsync(DateTimeOffset start, DateTimeOffset end, string timeZone, CancellationToken cancellationToken);

    Task<IReadOnlyList<Guid>> NotCheckedInSinceAsync(IReadOnlyCollection<Guid> gymUserIds, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>A kiosk's device token (#169: kiosks join their location's live front desk feed): its gym and location, or null.</summary>
    Task<KioskIdentity?> ValidateKioskTokenAsync(string token, CancellationToken cancellationToken);
}

public sealed record KioskIdentity(Guid GymId, Guid LocationId);

public sealed record HourlyCheckIns(Guid LocationId, int Hour, int Count);
