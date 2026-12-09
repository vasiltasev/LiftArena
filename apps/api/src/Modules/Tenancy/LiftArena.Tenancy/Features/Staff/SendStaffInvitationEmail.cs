using LiftArena.Identity.Contracts;
using LiftArena.Notifications.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LiftArena.Tenancy.Features.Staff;

/// <summary>Where links in emails point (the web app). Same setting as Identity's: Auth:WebBaseUrl.</summary>
internal sealed class WebLinkOptions
{
    public Uri WebBaseUrl { get; set; } = new("http://localhost:5173");
}

/// <summary>
/// Outbox handler for <see cref="StaffInvited"/>: creates the link now (it is never stored in the outbox) and emails
/// it with the gym's branding, in the invited person's language if they have an account, else the gym's language.
/// An event for an older version (resent or cancelled since) sends nothing.
/// </summary>
internal sealed class SendStaffInvitationEmail(
    TenancyDbContext db, InvitationTokens tokens, IIdentityApi identity, IEmailService emails, IOptions<WebLinkOptions> options)
    : IDomainEventHandler<StaffInvited>
{
    public async Task HandleAsync(StaffInvited domainEvent, CancellationToken cancellationToken)
    {
        // The outbox processor selected the gym (the message's tenant), so these reads pass row-level security.
        var invitation = await db.StaffInvitations.AsNoTracking().FirstOrDefaultAsync(i => i.Id == domainEvent.InvitationId, cancellationToken);
        if (invitation is null || invitation.TokenVersion != domainEvent.TokenVersion || invitation.AcceptedAt is not null || invitation.CancelledAt is not null)
        {
            return;
        }

        var gym = await db.Gyms.AsNoTracking().SingleAsync(g => g.Id == invitation.GymId, cancellationToken);
        var inviter = await db.GymUsers.AsNoTracking().Where(g => g.Id == invitation.InvitedByGymUserId).Select(g => g.UserId).FirstOrDefaultAsync(cancellationToken);
        var inviterContact = await identity.GetContactAsync(inviter, cancellationToken);
        var recipient = await identity.FindUserIdByEmailAsync(invitation.Email, cancellationToken) is { } userId
            ? await identity.GetContactAsync(userId, cancellationToken)
            : null;

        var token = tokens.Create(new InvitationTokenPayload(invitation.GymId, invitation.Id, invitation.TokenVersion), invitation.ExpiresAt);
        var link = new Uri(options.Value.WebBaseUrl, $"/invitations/accept?token={token}");
        var inviterName = inviterContact is null ? gym.Name : $"{inviterContact.FirstName} {inviterContact.LastName}";

        await emails.SendAsync(
            new EmailRequest(
                invitation.Email, recipient?.FirstName, recipient?.PreferredLanguage ?? gym.DefaultLanguage, gym.Id,
                new StaffInvitationContent(inviterName, invitation.Role, link, invitation.ExpiresAt),
                DedupeKey: $"tenancy.staff_invitation:{invitation.Id}:{invitation.TokenVersion}",
                TimeZone: gym.DefaultTimeZone,
                RecipientUserId: recipient?.UserId),
            cancellationToken);
    }
}
