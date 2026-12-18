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
    /// <summary>The gym's active Owners (#167: platform billing notices).</summary>
    Task<IReadOnlyList<Guid>> GetOwnerGymUserIdsAsync(Guid gymId, CancellationToken cancellationToken);

    Task<IReadOnlyList<GymSummary>> GetGymsWhereSoleOwnerAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The gym's ID if its public page is visible (operating), else null, e.g. for its public offers.</summary>
    Task<Guid?> GetPublicGymIdAsync(string slug, CancellationToken cancellationToken);

    /// <summary>A location's IANA time zone (allowance periods are calendar days / weeks / months there), or null if unknown.</summary>
    Task<string?> GetLocationTimeZoneAsync(Guid gymId, Guid locationId, CancellationToken cancellationToken);

    /// <summary>A location's name (#50, for notices such as low stock), or null.</summary>
    Task<string?> GetLocationNameAsync(Guid gymId, Guid locationId, CancellationToken cancellationToken);

    /// <summary>A location's weekly opening hours in local time (closing at or before opening = the next day).</summary>
    Task<IReadOnlyList<OpeningHoursDto>> GetOpeningHoursAsync(Guid gymId, Guid locationId, CancellationToken cancellationToken);

    /// <summary>Days a member with an overdue payment may still use the gym (GymSettings; defaults if never saved).</summary>
    Task<int> GetPaymentGracePeriodDaysAsync(Guid gymId, CancellationToken cancellationToken);

    /// <summary>How long a check-in counts as "in the gym" (occupancy, GymSettings.AutoCheckoutMinutes).</summary>
    Task<int> GetAutoCheckoutMinutesAsync(Guid gymId, CancellationToken cancellationToken);

    /// <summary>One person's presence at the gym (who they are, whether they may use it), or null if not part of it.</summary>
    Task<GymUserSummary?> GetGymUserAsync(Guid gymId, Guid gymUserId, CancellationToken cancellationToken);

    /// <summary>A signed-in person's place at a gym, by their account (#169: the live hub checks joins with it).</summary>
    Task<GymUserSummary?> FindGymUserAsync(Guid gymId, Guid userId, CancellationToken cancellationToken);

    /// <summary>Whether members may see the live occupancy (GymSettings.ShowOccupancyToMembers).</summary>
    Task<bool> ShowsOccupancyToMembersAsync(Guid gymId, CancellationToken cancellationToken);

    /// <summary>Several presences at once (e.g. names in the payments list); unknown IDs are left out.</summary>
    Task<IReadOnlyList<GymUserSummary>> GetGymUsersAsync(Guid gymId, IReadOnlyCollection<Guid> gymUserIds, CancellationToken cancellationToken);

    /// <summary>IDs of the gym's open locations (e.g. to check the locations an offer is limited to).</summary>
    Task<IReadOnlyList<Guid>> GetActiveLocationIdsAsync(Guid gymId, CancellationToken cancellationToken);

    /// <summary>The gym's look for emails: name, primary colour and public logo address. Null if the gym doesn't exist.</summary>
    Task<GymBrandingSummary?> GetBrandingAsync(Guid gymId, CancellationToken cancellationToken);

    /// <summary>The gym's booking rules (settings or their defaults), for Scheduling (#123 onwards).</summary>
    Task<BookingRules> GetBookingRulesAsync(Guid gymId, CancellationToken cancellationToken);

    /// <summary>The gym's active trainers and how many semi-personal members each takes on (#37).</summary>
    Task<IReadOnlyList<TrainerSummary>> GetTrainersAsync(Guid gymId, CancellationToken cancellationToken);

    /// <summary>Active trainers and specialists at the gym (#186: who a member may message), with their roles.</summary>
    Task<IReadOnlyList<GymUserSummary>> GetTrainersAndSpecialistsAsync(Guid gymId, CancellationToken cancellationToken);

    /// <summary>
    /// Announcements (#187): the active people of the gym matching the Tenancy part of an audience (any of the roles; home
    /// or assigned location; joined since; hand-picked). Empty filters match everyone. Call inside the gym's request.
    /// </summary>
    Task<IReadOnlyList<Guid>> GetAudienceAsync(TenancyAudience filter, CancellationToken cancellationToken);

    /// <summary>Analytics (#189): members who joined the gym in [start, end). Call inside the gym's request or job scope.</summary>
    Task<int> CountNewMembersAsync(DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken);

    /// <summary>
    /// Where an active staff member works (#121): their assigned open locations, or every open location for an Owner.
    /// Null when the person isn't active staff at this gym.
    /// </summary>
    Task<IReadOnlyList<Guid>?> GetStaffLocationIdsAsync(Guid gymId, Guid gymUserId, CancellationToken cancellationToken);

    /// <summary>The public profiles of those of these people who are active staff (#121); others are left out.</summary>
    Task<IReadOnlyList<StaffProfileSummary>> GetStaffProfilesAsync(Guid gymId, IReadOnlyCollection<Guid> gymUserIds, CancellationToken cancellationToken);

    /// <summary>
    /// Billing tells Tenancy what the gym's LiftArena subscription means for the gym (#38): Active (with <paramref name="paidUntil"/>
    /// for a bank transfer: read-only after that day), PastDue (still works, Stripe retries) or Cancelled (read-only).
    /// </summary>
    Task SetPlatformStatusAsync(Guid gymId, PlatformStatus status, DateTimeOffset? paidUntil, CancellationToken cancellationToken);

    /// <summary>Open locations and active members, for the plan's limits page.</summary>
    Task<GymUsage> GetUsageAsync(Guid gymId, CancellationToken cancellationToken);

    /// <summary>One gym's status, trial end and paid-until date (the subscription page).</summary>
    Task<GymAdminSummary?> GetGymStatusAsync(Guid gymId, CancellationToken cancellationToken);

    /// <summary>Every gym, newest first (platform admin).</summary>
    Task<IReadOnlyList<GymAdminSummary>> GetAllGymsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The daily trial check (#38): emails owners 4 days and 1 day before the trial ends (days 10 and 13), and marks
    /// trials that ran out without a plan as Suspended (they are read-only from that moment anyway).
    /// </summary>
    Task RunDailyTrialChecksAsync(CancellationToken cancellationToken);
}

public enum PlatformStatus
{
    Active,
    PastDue,
    Cancelled,
}

public sealed record OpeningHoursDto(DayOfWeek Day, TimeOnly Opens, TimeOnly Closes);

public sealed record GymUsage(int ActiveLocations, int ActiveMembers);

public sealed record GymAdminSummary(Guid Id, string Slug, string Name, GymStatus Status, DateTimeOffset? TrialEndsAt, DateTimeOffset? PaidUntil, DateTimeOffset CreatedAt);

/// <param name="MaxSemiPersonalClients">The trainer's limit of semi-personal members at a time (staff profile, default 15).</param>
/// <summary>GymSettings that decide bookings, waitlists and no-show blocks.</summary>
public sealed record BookingRules(
    int BookingOpensDaysBefore, int BookingClosesMinutesBefore, int CancellationCutoffHours, int WaitlistPromotionCutoffHours,
    int MinGroupDecisionHours, int NoShowLimit, int NoShowWindowDays, int NoShowBlockDays, bool LateCancelCountsAsNoShow,
    int AppointmentApprovalTimeoutHours = 24);

/// <param name="IsBookable">Members may see and book this person.</param>
public sealed record StaffProfileSummary(Guid GymUserId, Guid UserId, string? Bio, IReadOnlyList<string> Specialties, bool IsBookable);

public sealed record TrainerSummary(Guid GymUserId, Guid UserId, int MaxSemiPersonalClients);

/// <param name="Roles">"Member", "Trainer", ...: any of them.</param>
/// <param name="LocationIds">A member's home location or a staff member's assigned ones.</param>
public sealed record TenancyAudience(
    IReadOnlyCollection<string>? Roles = null, IReadOnlyCollection<Guid>? LocationIds = null, DateTimeOffset? JoinedSince = null,
    IReadOnlyCollection<Guid>? People = null);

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
