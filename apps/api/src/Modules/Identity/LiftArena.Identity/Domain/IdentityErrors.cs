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

    public static readonly Error LockedOut =
        Error.Forbidden("identity.locked_out", "Too many failed attempts; try again later.");

    public static readonly Error EmailTaken =
        Error.Conflict("identity.email_taken", "An account with this email already exists.");

    /// <summary>Unknown, expired, revoked or reused refresh token: the client must log in again.</summary>
    public static readonly Error RefreshTokenInvalid =
        Error.Unauthorized("identity.refresh_token_invalid", "The session has ended; log in again.");

    /// <summary>Confirmation or reset link that is wrong, expired, or already used.</summary>
    public static readonly Error LinkInvalid =
        Error.Validation("identity.link_invalid", "This link is invalid or has expired.");

    public static readonly Error SessionNotFound =
        Error.NotFound("identity.session_not_found", "No such session.");

    public const string PasswordTooShort = "identity.password_too_short";
    public const string DateOfBirthInvalid = "identity.date_of_birth_invalid";
    public const string LanguageInvalid = "identity.language_invalid";
    public const string GenderInvalid = "identity.gender_invalid";
}
