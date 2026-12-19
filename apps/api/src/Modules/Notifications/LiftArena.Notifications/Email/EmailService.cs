using LiftArena.Notifications.Contracts;
using LiftArena.Notifications.Domain;
using LiftArena.Notifications.Email.Sending;
using LiftArena.Notifications.Email.Templates;
using LiftArena.Notifications.Persistence;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace LiftArena.Notifications.Email;

/// <summary>
/// Send pipeline: refuse inside a request → delivery log (skip if already sent) → branding → render → provider →
/// record the result. A provider failure is recorded and rethrown, so the outbox retries the handler with backoff.
/// </summary>
internal sealed partial class EmailService(
    NotificationsDbContext db,
    EmailRenderer renderer,
    IEmailSender sender,
    ITenancyApi tenancy,
    IHttpContextAccessor httpContext,
    IOptions<EmailOptions> options,
    TimeProvider clock,
    ILogger<EmailService> logger) : IEmailService
{
    public async Task SendAsync(EmailRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // ADR 0004 as code: emails go out from outbox handlers only. Inside a request the change may still roll back,
        // and the user would wait for the email provider.
        if (httpContext.HttpContext is not null)
        {
            throw new InvalidOperationException(
                "Emails are sent from outbox event handlers, never inside an HTTP request. Raise a domain event instead.");
        }

        var log = await FindOrStartAsync(request, cancellationToken);
        if (log.Status is EmailStatus.Sent or EmailStatus.Skipped)
        {
            LogAlreadySent(log.Template, request.DedupeKey);
            return;
        }

        // ".local" can't receive mail (reserved): the demo accounts (#207). Mailpit takes them locally; a real provider
        // would only bounce them and hurt the sender's reputation.
        if (options.Value.Provider == EmailProvider.Brevo && log.ToAddress.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
        {
            log.MarkSkipped("undeliverable address");
            await db.SaveChangesAsync(cancellationToken);
            LogSkipped(log.Template);
            return;
        }

        if (await OverRecipientLimitAsync(log, cancellationToken))
        {
            log.MarkSkipped("recipient limit");
            await db.SaveChangesAsync(cancellationToken);
            LogSkipped(log.Template);
            return; // not an error: no retry
        }

        var branding = await BrandingAsync(request.GymId, cancellationToken);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(request.TimeZone);
        var email = await renderer.RenderAsync(request.Content, request.Language, request.RecipientName, zone, branding);
        var settings = options.Value;

        try
        {
            var messageId = await sender.SendAsync(
                new OutgoingEmail(
                    settings.FromAddress,
                    settings.FromName,
                    request.To,
                    request.RecipientName,
                    email.Subject,
                    email.Html,
                    email.Text,
                    request.Attachments ?? []),
                cancellationToken);

            log.MarkSent(email.Subject, sender.Name, messageId, clock.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
            LogSent(log.Template, sender.Name);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.MarkFailed(sender.Name, ex.Message);
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
    }

    /// <summary>
    /// Templates anyone can trigger for any address (no sign-in): at most <see cref="EmailOptions.AccountEmailsPerAddressPerHour"/>
    /// of them reach one address per hour, whatever IPs the requests came from. Receipts, invitations and other emails
    /// caused by the gym or the person themselves aren't limited.
    /// </summary>
    private async Task<bool> OverRecipientLimitAsync(EmailMessage log, CancellationToken cancellationToken)
    {
        if (!AnyoneCanTrigger.Contains(log.Template))
        {
            return false;
        }

        var since = clock.GetUtcNow().AddHours(-1);
        var address = log.ToAddress.ToLowerInvariant();
        var recent = await db.EmailMessages.CountAsync(
            e => e.ToAddress.ToLower() == address && e.Status == EmailStatus.Sent && e.SentAt > since && AnyoneCanTrigger.Contains(e.Template),
            cancellationToken);
        return recent >= options.Value.AccountEmailsPerAddressPerHour;
    }

    private static readonly string[] AnyoneCanTrigger = ["ConfirmEmail", "ResetPassword", "AccountExists"];

    private async Task<EmailMessage> FindOrStartAsync(EmailRequest request, CancellationToken cancellationToken)
    {
        var existing = await db.EmailMessages.FirstOrDefaultAsync(e => e.DedupeKey == request.DedupeKey, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        var log = EmailMessage.Start(
            request.DedupeKey, request.To, EmailRenderer.TemplateName(request.Content), request.Language, request.GymId,
            request.RecipientUserId);
        db.EmailMessages.Add(log);

        try
        {
            await db.SaveChangesAsync(cancellationToken); // the Pending row exists before the provider is called
            return log;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Someone wrote the same key a moment ago: use their row.
            db.Entry(log).State = EntityState.Detached;
            return await db.EmailMessages.FirstAsync(e => e.DedupeKey == request.DedupeKey, cancellationToken);
        }
    }

    private async Task<EmailBranding> BrandingAsync(Guid? gymId, CancellationToken cancellationToken)
    {
        if (gymId is not { } id || await tenancy.GetBrandingAsync(id, cancellationToken) is not { } gym)
        {
            return EmailBranding.LiftArena;
        }

        // The gym's primary colour in the header, with its logo when it has one (a public address: emails are read
        // days later, when a signed link would have expired).
        return new EmailBranding(gym.Name, gym.LogoUrl, gym.PrimaryColor);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Email {Template} already sent for {DedupeKey}; not sending again")]
    private partial void LogAlreadySent(string template, string dedupeKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Email {Template} not sent: the address reached its hourly limit of such emails")]
    private partial void LogSkipped(string template);

    [LoggerMessage(Level = LogLevel.Information, Message = "Email {Template} sent with {Provider}")]
    private partial void LogSent(string template, string provider);
}
