using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Notifications.Domain;

internal enum EmailStatus
{
    Pending,
    Sent,
    Failed,

    /// <summary>Not sent on purpose: too many emails anyone can trigger went to this address recently (review item 5).</summary>
    Skipped,
}

/// <summary>
/// One email that should exist once (delivery log). Written as Pending before the provider is called and found again
/// by its <see cref="DedupeKey"/>, so an outbox retry after a crash never sends an email that was already sent
/// (ADR 0004: idempotent consumers). Also the history support needs ("did the reset email go out?").
/// Not tenant-isolated: account emails have no gym, and the row is written from background handlers.
/// </summary>
internal sealed class EmailMessage : Entity, INotTenantScoped
{
    private EmailMessage(string dedupeKey, string toAddress, string template, string language, Guid? tenantGymId, Guid? recipientUserId)
    {
        RecipientUserId = recipientUserId;
        DedupeKey = dedupeKey;
        ToAddress = toAddress;
        Template = template;
        Language = language;
        TenantGymId = tenantGymId;
    }

    public string DedupeKey { get; private set; }

    public string ToAddress { get; private set; }

    /// <summary>Whose address this is, when known; used to forget it after an account deletion.</summary>
    public Guid? RecipientUserId { get; private set; }

    /// <summary>"ConfirmEmail", "Receipt", ...</summary>
    public string Template { get; private set; }

    public string Language { get; private set; }

    /// <summary>The gym the email is about (not named gym_id: that would mean a row-level security table).</summary>
    public Guid? TenantGymId { get; private set; }

    public string? Subject { get; private set; }

    public EmailStatus Status { get; private set; } = EmailStatus.Pending;

    public string? Provider { get; private set; }

    /// <summary>The provider's message ID (text, so not an *_id uuid column), for tracing a delivery at Brevo.</summary>
    public string? ProviderReference { get; private set; }

    public int Attempts { get; private set; }

    public string? LastError { get; private set; }

    public DateTimeOffset? SentAt { get; private set; }

    public static EmailMessage Start(string dedupeKey, string toAddress, string template, string language, Guid? gymId, Guid? recipientUserId) =>
        new(dedupeKey, toAddress, template, language, gymId, recipientUserId);

    /// <summary>The person deleted their account: keep the delivery record, drop the address.</summary>
    public void ForgetRecipient() => ToAddress = "deleted@deleted.invalid";

    public void MarkSent(string subject, string provider, string? providerReference, DateTimeOffset now)
    {
        Subject = subject;
        Provider = provider;
        ProviderReference = providerReference;
        Status = EmailStatus.Sent;
        Attempts++;
        LastError = null;
        SentAt = now;
    }

    /// <summary>Not sent: the address got its share of such emails already. Kept so support can see why.</summary>
    public void MarkSkipped(string reason)
    {
        Status = EmailStatus.Skipped;
        LastError = reason;
    }

    /// <summary>Failed for now; the outbox retries the handler, which tries this email again (same row).</summary>
    public void MarkFailed(string provider, string error)
    {
        Provider = provider;
        Status = EmailStatus.Failed;
        Attempts++;
        LastError = error.Length <= 2000 ? error : error[..2000];
    }
}
