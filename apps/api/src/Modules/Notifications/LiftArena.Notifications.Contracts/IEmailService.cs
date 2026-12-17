using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Notifications.Contracts;

/// <summary>
/// Sends one email from a template, in the recipient's language, with the gym's branding.
///
/// Only call it from an outbox event handler (<c>IDomainEventHandler</c>), never inside an HTTP request: the request
/// stays fast, and an email is never sent for a change that was rolled back (ADR 0004). Calling it during a request
/// throws. Handlers create secrets such as confirmation tokens right here, when the email is sent, so they are never
/// stored in the outbox.
///
/// Safe to call again for the same <see cref="EmailRequest.DedupeKey"/>: an email that was already sent is not sent
/// twice (outbox delivery is at least once).
/// </summary>
public interface IEmailService
{
    Task SendAsync(EmailRequest request, CancellationToken cancellationToken);
}

/// <param name="To">Recipient address.</param>
/// <param name="RecipientName">Shown in the greeting; null → a greeting without a name.</param>
/// <param name="Language">"mk" or "en" (User.PreferredLanguage, falling back to the gym's default language).</param>
/// <param name="GymId">The gym the email is about, for its branding; null for LiftArena account emails.</param>
/// <param name="Content">Which template, with its data.</param>
/// <param name="DedupeKey">
/// Unique per email that should exist once, e.g. "{outbox message id}:{template}:{recipient}". A retry with the same key
/// doesn't send again.
/// </param>
/// <param name="TimeZone">IANA zone for dates and times in the email (the location's), e.g. "Europe/Skopje".</param>
/// <param name="Attachments">Files to attach, e.g. the signed waiver PDF.</param>
/// <param name="RecipientUserId">The recipient's user ID when known, so their addresses can be forgotten if they delete their account.</param>
public sealed record EmailRequest(
    string To,
    string? RecipientName,
    string Language,
    Guid? GymId,
    EmailContent Content,
    string DedupeKey,
    string TimeZone = "Europe/Skopje",
    IReadOnlyList<EmailAttachment>? Attachments = null,
    Guid? RecipientUserId = null);

public sealed record EmailAttachment(string FileName, string ContentType, byte[] Content);

/// <summary>Base of every template's data. Each subtype is one template.</summary>
public abstract record EmailContent;

/// <summary>Confirm the email address after registering (#19).</summary>
public sealed record ConfirmEmailContent(Uri ConfirmUrl) : EmailContent;

/// <summary>
/// Someone tried to register with an address that already has an account (#76). Registration answers the same either
/// way, so only the owner of the address learns that it is registered.
/// </summary>
public sealed record AccountExistsContent(Uri SignInUrl, Uri ForgotPasswordUrl) : EmailContent;

/// <summary>Reset a forgotten password (#19).</summary>
public sealed record ResetPasswordContent(Uri ResetUrl, TimeSpan ValidFor) : EmailContent;

/// <summary>Invitation to join a gym's staff (#26).</summary>
public sealed record StaffInvitationContent(string InvitedByName, GymRole Role, Uri AcceptUrl, DateTimeOffset ExpiresAt) : EmailContent;

/// <summary>
/// A notification sent by email too (#166): its title and text, already in the person's language; a "Manage
/// notifications" link when the person may turn this kind off.
/// </summary>
public sealed record NotificationContent(string Title, string Body, Uri? ManageUrl) : EmailContent;

/// <summary>The gym's LiftArena trial ends soon (#38): sent to its owners 4 days and 1 day before.</summary>
public sealed record TrialEndingContent(int DaysLeft, DateTimeOffset TrialEndsAt, Uri ChoosePlanUrl) : EmailContent;

/// <summary>Receipt for a payment (#33, #35, POS later). "Not a fiscal receipt" is always printed (CLAUDE.md, Module 7).</summary>
public sealed record ReceiptContent(
    string ReceiptNumber,
    DateTimeOffset PaidAt,
    IReadOnlyList<ReceiptLine> Lines,
    Money Total,
    ReceiptPaymentMethod Method) : EmailContent;

public sealed record ReceiptLine(string Description, int Quantity, Money UnitPrice)
{
    public Money LineTotal => UnitPrice * Quantity;
}

public enum ReceiptPaymentMethod
{
    Card,
    Cash,
    BankTransfer,
}

/// <summary>Copy of a signed waiver (#39); the PDF goes in <see cref="EmailRequest.Attachments"/>.</summary>
public sealed record SignedWaiverContent(string WaiverTitle, int Version, DateTimeOffset SignedAt) : EmailContent;
