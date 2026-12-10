using LiftArena.Identity.Contracts;
using LiftArena.Notifications.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Features.Staff;
using LiftArena.Tenancy.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LiftArena.Tenancy.Features;

/// <summary>
/// Outbox handler for <see cref="TrialEndingSoon"/> (#38): each active Owner gets the reminder in their language, with a
/// link to choose a plan. A gym that chose a plan in the meantime gets nothing. One email per owner and reminder.
/// </summary>
internal sealed class SendTrialReminderEmail(TenancyDbContext db, IIdentityApi identity, IEmailService emails, IOptions<WebLinkOptions> options)
    : IDomainEventHandler<TrialEndingSoon>
{
    public async Task HandleAsync(TrialEndingSoon domainEvent, CancellationToken cancellationToken)
    {
        var gym = await db.Gyms.AsNoTracking().SingleAsync(g => g.Id == domainEvent.GymId, cancellationToken);
        if (gym.Status != GymStatus.Trial)
        {
            return;
        }

        var owners = await db.GymUsers.AsNoTracking()
            .Where(g => g.Status == GymUserStatus.Active && g.Roles.Any(r => r.Role == GymRole.Owner))
            .Select(g => g.UserId).ToListAsync(cancellationToken);
        var link = new Uri(options.Value.WebBaseUrl, "/dashboard/settings/subscription");
        foreach (var owner in await identity.GetContactsAsync(owners, cancellationToken))
        {
            await emails.SendAsync(
                new EmailRequest(
                    owner.Email, owner.FirstName, owner.PreferredLanguage, gym.Id,
                    new TrialEndingContent(domainEvent.DaysLeft, domainEvent.TrialEndsAt, link),
                    DedupeKey: $"tenancy.trial_ending:{gym.Id}:{domainEvent.DaysLeft}:{owner.UserId}",
                    TimeZone: gym.DefaultTimeZone,
                    RecipientUserId: owner.UserId),
                cancellationToken);
        }
    }
}
