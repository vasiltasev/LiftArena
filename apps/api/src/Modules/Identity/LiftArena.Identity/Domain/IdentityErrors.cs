using LiftArena.SharedKernel.Domain;

namespace LiftArena.Identity.Domain;

/// <summary>Error codes of the Identity module (translated in packages/shared).</summary>
internal static class IdentityErrors
{
    /// <summary>Wrong email or password: deliberately one message, so it doesn't reveal which accounts exist.</summary>
    public static readonly Error InvalidCredentials =
        Error.Unauthorized("identity.invalid_credentials", "Email or password is wrong.");

    public static readonly Error EmailNotConfirmed =
        Error.Forbidden("identity.email_not_confirmed", "Confirm your email address before logging in.");

    /// <summary>Too many wrong passwords for this email from this client (LoginThrottle); Retry-After says how long.</summary>
    public static readonly Error TooManyAttempts =
        Error.TooManyRequests("common.too_many_requests", "Too many failed attempts; try again later.");

    /// <summary>Unknown, expired, revoked or reused refresh token: the client must log in again.</summary>
    public static readonly Error RefreshTokenInvalid =
        Error.Unauthorized("identity.refresh_token_invalid", "The session has ended; log in again.");

    /// <summary>Confirmation or reset link that is wrong, expired, or already used.</summary>
    public static readonly Error LinkInvalid =
        Error.Validation("identity.link_invalid", "This link is invalid or has expired.");

    public static readonly Error SessionNotFound =
        Error.NotFound("identity.session_not_found", "No such session.");

    public static readonly Error WrongPassword =
        Error.Validation("identity.wrong_password", "The current password is wrong.");

    public static readonly Error SoleOwner =
        Error.Conflict("identity.sole_owner", "You are the only owner of a gym; add another owner first.");

    /// <summary>Upload missing, too large, not a JPEG / PNG / WebP, or not in the caller's own folder.</summary>
    public static readonly Error PhotoInvalid =
        Error.Validation("identity.photo_invalid", "Upload a JPEG, PNG or WebP image up to 2 MB.");

    public const string PasswordTooShort = "identity.password_too_short";
    public const string DateOfBirthInvalid = "identity.date_of_birth_invalid";
    public const string LanguageInvalid = "identity.language_invalid";
    public const string GenderInvalid = "identity.gender_invalid";
}
