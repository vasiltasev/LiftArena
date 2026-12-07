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

        await db.SaveChangesAsync(cancellationToken);
    }
}
