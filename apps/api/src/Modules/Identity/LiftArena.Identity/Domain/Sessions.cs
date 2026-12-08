using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Identity.Domain;

internal enum SessionEndReason
{
    Logout,
    LogoutAll,
    RevokedByUser,
    TokenReuse,
    PasswordReset,
    AccountDeleted,
}

/// <summary>
/// One logged-in device ("Ana's iPhone"). Its refresh tokens form a chain: each refresh replaces the token with a new
/// one. Shown in /me/sessions; ending it logs that device out. Access tokens carry its ID as the "sid" claim.
/// </summary>
internal sealed class UserSession : Entity, INotTenantScoped
{
    private UserSession(Guid userId, string deviceName, DateTimeOffset now, DateTimeOffset expiresAt)
    {
        UserId = userId;
        DeviceName = deviceName;
        LastUsedAt = now;
        ExpiresAt = expiresAt;
    }

    /// <summary>For EF Core, which materializes rows without the factory method.</summary>
    private UserSession() => DeviceName = null!;

    public Guid UserId { get; private set; }

    public string DeviceName { get; private set; }

    public DateTimeOffset LastUsedAt { get; private set; }

    /// <summary>Sliding: every refresh moves it forward, so an unused device is logged out after the refresh lifetime.</summary>
    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? EndedAt { get; private set; }

    public SessionEndReason? EndReason { get; private set; }

    public static UserSession Start(Guid userId, string deviceName, DateTimeOffset now, TimeSpan lifetime) =>
        new(userId, deviceName, now, now + lifetime);

    public bool IsActive(DateTimeOffset now) => EndedAt is null && ExpiresAt > now;

    public void Touch(DateTimeOffset now, TimeSpan lifetime)
    {
        LastUsedAt = now;
        ExpiresAt = now + lifetime;
    }

    public void End(SessionEndReason reason, DateTimeOffset now)
    {
        if (EndedAt is not null)
        {
            return;
        }

        EndedAt = now;
        EndReason = reason;
    }
}

/// <summary>
/// One refresh token. Only its SHA-256 hash is stored: the token is 256 random bits, so (unlike a password) it can't
/// be guessed, and a fast unsalted hash is enough; a stolen database doesn't reveal usable tokens.
/// </summary>
internal sealed class RefreshToken : Entity, INotTenantScoped
{
    private RefreshToken(Guid sessionId, Guid userId, string tokenHash, DateTimeOffset expiresAt)
    {
        SessionId = sessionId;
        UserId = userId;
        TokenHash = tokenHash;
        ExpiresAt = expiresAt;
    }

    public Guid SessionId { get; private set; }

    public Guid UserId { get; private set; }

    public string TokenHash { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    /// <summary>
    /// Set when the token was used to refresh. Presenting it again after the grace period means it was stolen (or
    /// replayed); within it, the client most likely never received the answer (see <see cref="ReplacedAt"/>).
    /// </summary>
    public Guid? ReplacedByTokenId { get; private set; }

    /// <summary>When it was used to refresh; starts the short grace period for lost responses.</summary>
    public DateTimeOffset? ReplacedAt { get; private set; }

    public static RefreshToken Issue(Guid sessionId, Guid userId, string tokenHash, DateTimeOffset expiresAt) =>
        new(sessionId, userId, tokenHash, expiresAt);

    public void ReplaceWith(RefreshToken next, DateTimeOffset now)
    {
        ReplacedByTokenId = next.Id;
        ReplacedAt = now;
    }
}
