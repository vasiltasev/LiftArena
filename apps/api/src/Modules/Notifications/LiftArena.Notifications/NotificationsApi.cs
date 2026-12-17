using LiftArena.Notifications.Contracts;
using LiftArena.Notifications.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Notifications;

internal sealed class NotificationsApi(NotificationsDbContext db, InApp.EmailDeliveries emails, TimeProvider clock) : INotificationsApi
{
    public Task<int> SendDueAsync(CancellationToken cancellationToken) => emails.SendDueAsync(cancellationToken);

    public async Task<int> CleanupAsync(TimeSpan olderThan, CancellationToken cancellationToken)
    {
        var before = clock.GetUtcNow() - olderThan;
        var old = db.Notifications.Where(n => n.CreatedAt < before).Select(n => n.Id);
        await db.Deliveries.Where(d => old.Contains(d.NotificationId)).ExecuteDeleteAsync(cancellationToken);
        return await db.Notifications.Where(n => n.CreatedAt < before).ExecuteDeleteAsync(cancellationToken);
    }
}
