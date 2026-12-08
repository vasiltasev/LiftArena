using System.ComponentModel.DataAnnotations;
using System.Text;

namespace LiftArena.Identity.Tokens;

/// <summary>"Auth" settings; validated at startup.</summary>
internal sealed class AuthOptions : IValidatableObject
{
    public const string Section = "Auth";

    [Required]
    public string Issuer { get; set; } = "liftarena-api";

    [Required]
    public string Audience { get; set; } = "liftarena-apps";

    /// <summary>HMAC-SHA256 key, at least 32 bytes. Development has one in appsettings; Azure reads it from Key Vault.</summary>
    public string SigningKey { get; set; } = string.Empty;

    /// <summary>Every request also checks the token's session (see SessionCheck), so logging out takes effect at once.</summary>
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// A refresh token that was replaced less than this long ago may be used once more: the client probably sent the
    /// refresh but never got the answer (bad signal, app killed), so it still holds the old token. Without this, a
    /// lost response would look like token theft and end the session. Short, so a stolen token is still caught.
    /// </summary>
    public TimeSpan RefreshReuseGracePeriod { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Sliding session lifetime: a device unused for this long has to log in again.</summary>
    public TimeSpan RefreshTokenLifetime { get; set; } = TimeSpan.FromDays(30);

    public TimeSpan PasswordResetLinkLifetime { get; set; } = TimeSpan.FromHours(1);

    public TimeSpan ConfirmationLinkLifetime { get; set; } = TimeSpan.FromDays(2);

    /// <summary>Where links in emails point (the web app), e.g. http://localhost:5173.</summary>
    [Required]
    public Uri WebBaseUrl { get; set; } = new("http://localhost:5173");

    public byte[] SigningKeyBytes => Encoding.UTF8.GetBytes(SigningKey);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (SigningKeyBytes.Length < 32)
        {
            yield return new ValidationResult("Auth:SigningKey must be at least 32 bytes (HMAC-SHA256).", [nameof(SigningKey)]);
        }
    }
}
