using LiftArena.Notifications.Domain;
using LiftArena.Notifications.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LiftArena.Notifications.Push;

/// <summary>
/// Sends due push deliveries (#168) to every active phone of the person (quiet hours and preferences were decided when
/// the delivery was written, #165), then checks Expo's receipts and disables phones whose token died. Without
/// Push:Enabled the message is only logged and the delivery marked skipped (local development).
/// </summary>
internal sealed partial class PushDeliveries(NotificationsDbContext db, ExpoPushClient expo, IOptions<PushOptions> options, TimeProvider clock, ILogger<PushDeliveries> logger)
{
    public async Task<int> SendDueAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var due = await (
            from d in db.Deliveries
            join n in db.Notifications on d.NotificationId equals n.Id
            where d.Channel == NotificationChannel.Push && d.Status == DeliveryStatus.Pending && d.NextAttemptAt <= now
            orderby d.NextAttemptAt
            select new { Delivery = d, Notification = n }).Take(100).ToListAsync(cancellationToken);
        var sent = 0;
        foreach (var item in due)
        {
            var (delivery, notification) = (item.Delivery, item.Notification);
            var devices = await db.PushDevices.Where(p => p.UserId == notification.UserId && p.DisabledAt == null).ToListAsync(cancellationToken);
            if (devices.Count == 0)
            {
                delivery.Skip("NoDevice");
            }
            else if (!options.Value.Enabled)
            {
                LogNotSent(notification.Title, devices.Count);
                delivery.Skip("PushNotConfigured");
            }
            else
            {
                try
                {
                    var data = new Dictionary<string, string> { ["notificationId"] = notification.Id.ToString(), ["link"] = notification.Link ?? "" };
                    var tickets = await expo.SendAsync([.. devices.Select(d => new ExpoMessage(d.Token, notification.Title, notification.Body, data))], cancellationToken);
                    for (var i = 0; i < tickets.Count && i < devices.Count; i++)
                    {
                        if (tickets[i].Status == "ok" && tickets[i].Id is { } id)
                        {
                            db.PushTickets.Add(PushTicket.For(devices[i].Id, id));
                        }
                        else if (tickets[i].Details?.Error == "DeviceNotRegistered")
                        {
                            devices[i].Disable(now); // the app was uninstalled or the token changed
                        }
                    }

                    delivery.Sent(clock.GetUtcNow(), null);
                    sent++;
                }
                catch (HttpRequestException e)
                {
                    delivery.Fail(e.Message, clock.GetUtcNow());
                }
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        await CheckReceiptsAsync(cancellationToken);
        return sent;
    }

    /// <summary>Receipts are ready about 15 minutes after sending; a dead token disables its phone.</summary>
    private async Task CheckReceiptsAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var ready = now.AddMinutes(-15);
        var tickets = await db.PushTickets.Where(t => t.CheckedAt == null && t.CreatedAt <= ready).Take(300).ToListAsync(cancellationToken);
        if (tickets.Count == 0 || !options.Value.Enabled)
        {
            return;
        }

        var receipts = await expo.ReceiptsAsync([.. tickets.Select(t => t.TicketRef)], cancellationToken);
        var dead = tickets.Where(t => receipts.TryGetValue(t.TicketRef, out var r) && r.Details?.Error == "DeviceNotRegistered").Select(t => t.DeviceId).ToHashSet();
        foreach (var device in await db.PushDevices.Where(d => dead.Contains(d.Id)).ToListAsync(cancellationToken))
        {
            device.Disable(now);
        }

        tickets.ForEach(t => t.Checked(now));
        await db.SaveChangesAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Push not configured: would send \"{Title}\" to {Devices} device(s)")]
    private partial void LogNotSent(string title, int devices);
}
