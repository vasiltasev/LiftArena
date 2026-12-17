using LiftArena.Identity.Contracts;
using LiftArena.Notifications.Persistence;
using LiftArena.SharedKernel.Messaging;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Notifications.Email;

/// <summary>Account deleted: the delivery log keeps that emails were sent, but not to which address.</summary>
internal sealed class ForgetDeletedUser(NotificationsDbContext db) : IDomainEventHandler<UserDeleted>
{
    public async Task HandleAsync(UserDeleted domainEvent, CancellationToken cancellationToken)
    {
        var messages = await db.EmailMessages.Where(e => e.RecipientUserId == domainEvent.UserId).ToListAsync(cancellationToken);
        foreach (var message in messages)
        {
            message.ForgetRecipient();
        }

        // In-app notifications are personal data too (#164): gone with the account (deliveries cascade).
        await db.Notifications.Where(n => n.UserId == domainEvent.UserId).ExecuteDeleteAsync(cancellationToken);
        await db.PushDevices.Where(d => d.UserId == domainEvent.UserId).ExecuteDeleteAsync(cancellationToken); // tickets cascade (#168)
        await db.SaveChangesAsync(cancellationToken);
    }
}
