using LiftArena.Identity.Contracts;
using LiftArena.Notifications.Contracts;
using LiftArena.Notifications.Domain;
using LiftArena.Notifications.Persistence;
using LiftArena.Tenancy.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LiftArena.Notifications.InApp;

/// <summary>Where "Manage notifications" links point (the web app): the same setting as Identity's, Auth:WebBaseUrl.</summary>
internal sealed class NotificationLinkOptions
{
    public Uri WebBaseUrl { get; set; } = new("http://localhost:5173");
}

/// <summary>
/// Sends due email deliveries (#166) through <see cref="IEmailService"/> (branded, mk / en, deduplicated by delivery):
/// the notification's own title and text, with a settings link when the person may turn the category off. A failure
/// is recorded on the delivery and retried with backoff. Push deliveries are sent by the push sender (#168).
/// </summary>
internal sealed class EmailDeliveries(
    NotificationsDbContext db, IEmailService emails, IIdentityApi identity, ITenancyApi tenancy, IOptions<NotificationLinkOptions> links, TimeProvider clock)
{
    public async Task<int> SendDueAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var due = await (
            from d in db.Deliveries
            join n in db.Notifications on d.NotificationId equals n.Id
            where d.Channel == NotificationChannel.Email && d.Status == DeliveryStatus.Pending && d.NextAttemptAt <= now
            orderby d.NextAttemptAt
            select new { Delivery = d, Notification = n }).Take(50).ToListAsync(cancellationToken);
        var sent = 0;
        foreach (var item in due)
        {
            var (delivery, notification) = (item.Delivery, item.Notification);
            if (await identity.GetContactAsync(notification.UserId, cancellationToken) is not { } contact)
            {
                delivery.Skip("NoRecipient");
                await db.SaveChangesAsync(cancellationToken);
                continue;
            }

            var gym = await tenancy.GetGymByIdAsync(notification.TenantGymId, cancellationToken);
            var manage = NotificationRules.Categories[notification.Category].CanTurnOff ? new Uri(links.Value.WebBaseUrl, "/account#notifications") : null;
            try
            {
                await emails.SendAsync(
                    new EmailRequest(
                        contact.Email, contact.FirstName, contact.PreferredLanguage is "mk" or "en" ? contact.PreferredLanguage : gym?.DefaultLanguage ?? "mk",
                        notification.TenantGymId, new NotificationContent(notification.Title, notification.Body, manage),
                        DedupeKey: $"notification:{delivery.Id}", TimeZone: gym?.DefaultTimeZone ?? "Europe/Skopje", RecipientUserId: contact.UserId),
                    cancellationToken);
                delivery.Sent(clock.GetUtcNow(), null);
                sent++;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                delivery.Fail(e.Message, clock.GetUtcNow());
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        return sent;
    }
}
