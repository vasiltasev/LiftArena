using LiftArena.Identity.Domain;
using LiftArena.Identity.Features;
using LiftArena.Identity.Tokens;
using LiftArena.Notifications.Contracts;
using LiftArena.SharedKernel.Messaging;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace LiftArena.Identity.Email;

/// <summary>
/// Outbox handlers that turn account events into emails (ADR 0004 + #18). The secret token is created here, when the
/// email is sent, so the outbox only ever says "send user X a confirmation", never the token itself.
/// </summary>
internal sealed class SendConfirmationEmail(UserManager<User> users, IEmailService emails, IOptions<AuthOptions> options)
    : IDomainEventHandler<ConfirmationRequested>
{
    public async Task HandleAsync(ConfirmationRequested domainEvent, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(domainEvent.UserId.ToString());
        if (user is null || user.EmailConfirmed)
        {
            return; // confirmed in the meantime: nothing to send
        }

        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        var link = Link(options.Value.WebBaseUrl, "confirm-email", user.Id, token);

        await emails.SendAsync(
            new EmailRequest(
                user.Email, user.FirstName, user.PreferredLanguage, GymId: null, new ConfirmEmailContent(link),
                DedupeKey: $"identity.confirm:{user.Id}:{domainEvent.OccurredAt.UtcTicks}",
                RecipientUserId: user.Id),
            cancellationToken);
    }

    internal static Uri Link(Uri webBaseUrl, string page, Guid userId, string token) =>
        new(webBaseUrl, $"/{page}?userId={userId}&token={EmailLinkEndpoints.Encode(token)}");
}

/// <summary>
/// "You already have an account": registration doesn't say so (it would reveal who is registered), the address's
/// owner reads it here. At most one per hour per account, so repeated attempts can't flood the inbox.
/// </summary>
internal sealed class SendAccountExistsEmail(UserManager<User> users, IEmailService emails, IOptions<AuthOptions> options)
    : IDomainEventHandler<RegistrationAttempted>
{
    public async Task HandleAsync(RegistrationAttempted domainEvent, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(domainEvent.UserId.ToString());
        if (user is null || user.DeletedAt is not null)
        {
            return;
        }

        var web = options.Value.WebBaseUrl;
        var hour = domainEvent.OccurredAt.UtcDateTime.ToString("yyyyMMddHH", System.Globalization.CultureInfo.InvariantCulture);
        await emails.SendAsync(
            new EmailRequest(
                user.Email, user.FirstName, user.PreferredLanguage, GymId: null,
                new AccountExistsContent(new Uri(web, "/sign-in"), new Uri(web, "/forgot-password")),
                DedupeKey: $"identity.account_exists:{user.Id}:{hour}",
                RecipientUserId: user.Id),
            cancellationToken);
    }
}

internal sealed class SendPasswordResetEmail(UserManager<User> users, IEmailService emails, IOptions<AuthOptions> options)
    : IDomainEventHandler<PasswordResetRequested>
{
    public async Task HandleAsync(PasswordResetRequested domainEvent, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(domainEvent.UserId.ToString());
        if (user is null)
        {
            return;
        }

        var token = await users.GeneratePasswordResetTokenAsync(user);
        var settings = options.Value;
        var link = SendConfirmationEmail.Link(settings.WebBaseUrl, "reset-password", user.Id, token);

        await emails.SendAsync(
            new EmailRequest(
                user.Email, user.FirstName, user.PreferredLanguage, GymId: null,
                new ResetPasswordContent(link, settings.PasswordResetLinkLifetime),
                DedupeKey: $"identity.reset:{user.Id}:{domainEvent.OccurredAt.UtcTicks}",
                RecipientUserId: user.Id),
            cancellationToken);
    }
}
