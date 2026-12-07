namespace LiftArena.Notifications.Email.Sending;

/// <summary>A finished email, ready for a provider.</summary>
internal sealed record OutgoingEmail(
    string FromAddress,
    string FromName,
    string To,
    string? ToName,
    string Subject,
    string Html,
    string Text,
    IReadOnlyList<Contracts.EmailAttachment> Attachments);

/// <summary>
/// The port to an email provider (ports and adapters, like IPaymentProvider): <see cref="SmtpEmailSender"/> for
/// Mailpit / any SMTP server, <see cref="BrevoEmailSender"/> for Brevo. Returns the provider's message ID. Failures are
/// thrown; the outbox retries with backoff, so senders don't retry themselves.
/// </summary>
internal interface IEmailSender
{
    string Name { get; }

    Task<string?> SendAsync(OutgoingEmail email, CancellationToken cancellationToken);
}

internal sealed class EmailSendException(string message, Exception? inner = null) : Exception(message, inner);
