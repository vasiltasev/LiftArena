using LiftArena.SharedKernel.Domain;

namespace LiftArena.Identity.Contracts;

/// <summary>What other modules may ask Identity about a person. They never read Identity's tables.</summary>
public interface IIdentityApi
{
    /// <summary>Name, email and language, e.g. to email someone in their language. Null if the user doesn't exist.</summary>
    Task<UserContact?> GetContactAsync(Guid userId, CancellationToken cancellationToken);
}

public sealed record UserContact(Guid UserId, string Email, string FirstName, string LastName, string PreferredLanguage);

/// <summary>Someone created an account (not yet confirmed). Public so other modules can react, e.g. analytics.</summary>
[EventName("identity.user_registered")]
public sealed record UserRegistered(Guid UserId, DateTimeOffset OccurredAt) : IDomainEvent;
