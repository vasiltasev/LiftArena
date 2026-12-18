using LiftArena.Notifications.Contracts;
using LiftArena.Notifications.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Notifications;

internal sealed class NotificationsApi(
    NotificationsDbContext db, InApp.EmailDeliveries emails, Push.PushDeliveries push, Microsoft.Extensions.DependencyInjection.IServiceScopeFactory scopes, TimeProvider clock)
    : INotificationsApi
{
    /// <summary>Scheduled announcements that are due first (#187), so their notifications go out in the same run.</summary>
    public async Task<int> SendDueAsync(CancellationToken cancellationToken) =>
        await Announcements.AnnouncementSender.SendDueAsync(scopes, db, clock, cancellationToken)
        + await emails.SendDueAsync(cancellationToken) + await push.SendDueAsync(cancellationToken);

    public async Task<int> CleanupAsync(TimeSpan olderThan, CancellationToken cancellationToken)
    {
        var before = clock.GetUtcNow() - olderThan;
        var old = db.Notifications.Where(n => n.CreatedAt < before).Select(n => n.Id);
        await db.Deliveries.Where(d => old.Contains(d.NotificationId)).ExecuteDeleteAsync(cancellationToken);
        // The email log too (review item 10): it dedupes outbox retries (kept 7 days) and limits emails per hour.
        var emails = await db.EmailMessages.Where(e => e.CreatedAt < before).ExecuteDeleteAsync(cancellationToken);
        return emails + await db.Notifications.Where(n => n.CreatedAt < before).ExecuteDeleteAsync(cancellationToken);
    }
}
