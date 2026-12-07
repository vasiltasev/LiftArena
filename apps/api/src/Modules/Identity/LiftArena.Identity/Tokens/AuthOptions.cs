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

    /// <summary>Short, because an access token can't be revoked: logging out ends the session, and the access token dies within this time.</summary>
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(15);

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
