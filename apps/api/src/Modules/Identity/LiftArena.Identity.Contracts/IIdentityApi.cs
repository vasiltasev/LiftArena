using LiftArena.SharedKernel.Domain;

namespace LiftArena.Identity.Contracts;

/// <summary>What other modules may ask Identity about a person. They never read Identity's tables.</summary>
public interface IIdentityApi
{
    /// <summary>Name, email and language, e.g. to email someone in their language. Null if the user doesn't exist.</summary>
    Task<UserContact?> GetContactAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The account with this email (any capitalisation), or null. E.g. linking demo people to demo gyms.</summary>
    Task<Guid?> FindUserIdByEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>Whether the person gave an emergency contact (required to join a gym as a member).</summary>
    Task<bool> HasEmergencyContactAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// One page of people among <paramref name="userIds"/> (e.g. a gym's members), filtered by name, email or phone and
    /// sorted by last name. The caller decides who is in the set; Identity only filters, sorts and pages, because the
    /// names live here and modules can't join each other's tables. Fine for a few thousand IDs per gym.
    /// </summary>
    Task<PeoplePage> SearchPeopleAsync(IReadOnlyCollection<Guid> userIds, string? search, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Everything the gym's staff may see about a person (member detail), with a short-lived photo link. Null if unknown.</summary>
    Task<PersonProfile?> GetProfileAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Contacts of several people at once (e.g. the staff list). Unknown IDs are left out.</summary>
    Task<IReadOnlyList<UserContact>> GetContactsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    /// <summary>
    /// The registration rules applied to an account another module is about to create (e.g. accepting a staff
    /// invitation). Field name (camelCase) → error codes; empty when valid. One set of rules, owned by Identity.
    /// </summary>
    IReadOnlyDictionary<string, string[]> ValidateNewAccount(NewAccount account);

    /// <summary>
    /// Creates an account whose email is already confirmed, because the caller has proof the person owns the inbox
    /// (they opened a link sent there). Returns null if the email already has an account. Validate first.
    /// </summary>
    Task<Guid?> CreateConfirmedAccountAsync(NewAccount account, CancellationToken cancellationToken);

    /// <summary>
    /// Daily cleanup (review item 10): refresh tokens past their expiry, and sessions that ended or expired more than 90
    /// days ago (their tokens go with them). Returns how many rows were deleted.
    /// </summary>
    Task<int> CleanupAsync(CancellationToken cancellationToken);
}

public sealed record PersonSummary(Guid UserId, string FirstName, string LastName, string Email, string PhoneNumber);

public sealed record PeoplePage(IReadOnlyList<PersonSummary> Items, int TotalCount);

/// <param name="PhotoUrl">A read link valid for a few minutes (photos are private), or null.</param>
public sealed record PersonProfile(
    Guid UserId,
    string FirstName,
    string LastName,
    string Email,
    string PhoneNumber,
    DateOnly DateOfBirth,
    string Gender,
    string PreferredLanguage,
    string? EmergencyContactName,
    string? EmergencyContactPhone,
    Uri? PhotoUrl);

/// <summary>The registration fields (same rules as POST /auth/register).</summary>
public sealed record NewAccount(
    string Email,
    string Password,
    string FirstName,
    string LastName,
    string PhoneNumber,
    DateOnly DateOfBirth,
    string Gender,
    string PreferredLanguage,
    string? EmergencyContactName,
    string? EmergencyContactPhone);

public sealed record UserContact(Guid UserId, string Email, string FirstName, string LastName, string PreferredLanguage);

/// <summary>Someone created an account (not yet confirmed). Public so other modules can react, e.g. analytics.</summary>
[EventName("identity.user_registered")]
public sealed record UserRegistered(Guid UserId, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>
/// An account was deleted and Identity anonymized its own data. Every module that stores personal data about the
/// person cleans it up in its own handler (Tenancy: leaves gyms, clears staff notes; Notifications: forgets email
/// addresses; Billing later: cancels subscriptions). IDs stay, so history remains consistent.
/// </summary>
[EventName("identity.user_deleted")]
public sealed record UserDeleted(Guid UserId, DateTimeOffset OccurredAt) : IDomainEvent;
