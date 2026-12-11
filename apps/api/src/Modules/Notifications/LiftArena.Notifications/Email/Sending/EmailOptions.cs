using System.ComponentModel.DataAnnotations;

namespace LiftArena.Notifications.Email.Sending;

internal enum EmailProvider
{
    /// <summary>Any SMTP server; locally Mailpit (http://localhost:8025), which catches every email.</summary>
    Smtp,

    /// <summary>Brevo's transactional email HTTP API (production).</summary>
    Brevo,
}

/// <summary>"Email" settings. Checked when the app starts (ValidateOnStart), so a missing Brevo key fails at boot, not at the first email.</summary>
internal sealed class EmailOptions : IValidatableObject
{
    public const string Section = "Email";

    public EmailProvider Provider { get; set; } = EmailProvider.Smtp;

    [Required, EmailAddress]
    public string FromAddress { get; set; } = "no-reply@liftarena.app";

    [Required]
    public string FromName { get; set; } = "LiftArena";

    public SmtpSettings Smtp { get; set; } = new();

    public BrevoSettings Brevo { get; set; } = new();

    /// <summary>
    /// Emails anyone can trigger for any address (confirmation, password reset, "you already have an account") per
    /// address and hour. Per-IP rate limits don't stop someone with many IPs from flooding one inbox; this does.
    /// </summary>
    public int AccountEmailsPerAddressPerHour { get; set; } = 5;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Provider == EmailProvider.Smtp && string.IsNullOrWhiteSpace(Smtp.Host))
        {
            yield return new ValidationResult("Email:Smtp:Host is required when Email:Provider is Smtp.");
        }

        if (Provider == EmailProvider.Brevo && string.IsNullOrWhiteSpace(Brevo.ApiKey))
        {
            yield return new ValidationResult("Email:Brevo:ApiKey is required when Email:Provider is Brevo (Key Vault in Azure).");
        }
    }

    internal sealed class SmtpSettings
    {
        public string Host { get; set; } = "localhost";

        public int Port { get; set; } = 1025;

        /// <summary>False for Mailpit (plain local SMTP); true for a real server on port 587.</summary>
        public bool UseStartTls { get; set; }

        public string? Username { get; set; }

        public string? Password { get; set; }
    }

    internal sealed class BrevoSettings
    {
        public string? ApiKey { get; set; }

        public Uri BaseUrl { get; set; } = new("https://api.brevo.com/v3/");
    }
}
