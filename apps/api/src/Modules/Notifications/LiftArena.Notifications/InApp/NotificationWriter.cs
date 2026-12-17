using System.Globalization;
using LiftArena.Identity.Contracts;
using LiftArena.Notifications.Domain;
using LiftArena.Notifications.Persistence;
using LiftArena.Scheduling.Contracts;
using LiftArena.Tenancy.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LiftArena.Notifications.InApp;

/// <summary>
/// Writes one notification for one person (#164): finds their account and language (fallback: the gym's), renders
/// the text, and adds a pending delivery per extra channel of the category. Called from outbox handlers only, so the
/// change that caused it is already saved. The dedupe key (event + person) makes a redelivered event change nothing.
/// </summary>
internal sealed class NotificationWriter(
    NotificationsDbContext db, ITenancyApi tenancy, IIdentityApi identity, Microsoft.AspNetCore.SignalR.IHubContext<Live.LiveHub> hub, TimeProvider clock)
{
    public Task NotifyAsync(
        Guid gymId, Guid gymUserId, string type, NotificationCategory category, string eventKey, IReadOnlyDictionary<string, string> values, string? link,
        CancellationToken cancellationToken) =>
        NotifyAsync(gymId, gymUserId, type, category, eventKey, language => NotificationText.Render(type, language, values), link, false, cancellationToken);

    /// <summary>
    /// The same, with text written by a person (announcements, #187): <paramref name="render"/> picks it for the
    /// recipient's language. <paramref name="alsoEmail"/> adds email to the category's channels.
    /// </summary>
    /// <returns>Whether a notification was written (false: left the gym, deleted account, or already written).</returns>
    public async Task<bool> NotifyAsync(
        Guid gymId, Guid gymUserId, string type, NotificationCategory category, string eventKey, Func<string, (string Title, string Body)> render, string? link,
        bool alsoEmail, CancellationToken cancellationToken)
    {
        if (await tenancy.GetGymUserAsync(gymId, gymUserId, cancellationToken) is not { } gymUser
            || await identity.GetContactAsync(gymUser.UserId, cancellationToken) is not { } contact)
        {
            return false; // left the gym or deleted the account
        }

        var dedupe = $"{eventKey}:{gymUser.UserId}";
        if (await db.Notifications.AnyAsync(n => n.DedupeKey == dedupe, cancellationToken))
        {
            return false;
        }

        var language = await LanguageAsync(gymId, contact.PreferredLanguage, cancellationToken);
        var (title, body) = render(language);
        var notification = Notification.Create(gymUser.UserId, gymId, type, category, title, body, link, dedupe);
        db.Notifications.Add(notification);
        var now = clock.GetUtcNow();
        var rule = NotificationRules.Categories[category];
        var turnedOff = rule.CanTurnOff
            ? await db.Preferences.Where(p => p.UserId == gymUser.UserId && p.Category == category && !p.Enabled).Select(p => p.Channel).ToListAsync(cancellationToken)
            : [];
        var zone = TimeZoneInfo.FindSystemTimeZoneById((await tenancy.GetGymByIdAsync(gymId, cancellationToken))?.DefaultTimeZone ?? "Europe/Skopje");
        foreach (var channel in NotificationRules.Channels(category).Concat(alsoEmail ? [NotificationChannel.Email] : []).Distinct())
        {
            // Quiet hours hold push messages until 08:00 local, unless urgent (#165); email can wait in the inbox anyway.
            var notBefore = channel == NotificationChannel.Push && !rule.Urgent ? QuietHours.NotBefore(now, zone) : now;
            var delivery = NotificationDelivery.For(notification, channel, notBefore);
            if (turnedOff.Contains(channel))
            {
                delivery.Skip("TurnedOff"); // still in the inbox, never pushed / emailed
            }

            db.Deliveries.Add(delivery);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear(); // the same event handled twice at the same moment: the other one wrote it
            return false;
        }

        // A hint for open apps (#169): the bell's unread count refetches.
        await Microsoft.AspNetCore.SignalR.ClientProxyExtensions.SendAsync(
            hub.Clients.Group(Live.LiveHub.User(gymUser.UserId)), "NotificationCreated", new { notification.Id }, cancellationToken);
        return true;
    }

    /// <summary>"Thu 17 Dec 18:30" in the location's time and the person's language (an empty string when unknown).</summary>
    public async Task<string> WhenAsync(Guid gymId, ActivitySummary? activity, string language, CancellationToken cancellationToken)
    {
        if (activity is null)
        {
            return "";
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(await tenancy.GetLocationTimeZoneAsync(gymId, activity.LocationId, cancellationToken) ?? "Europe/Skopje");
        return TimeZoneInfo.ConvertTime(activity.StartsAt, zone).ToString("ddd d MMM HH:mm", Culture(language));
    }

    public async Task<string> DateAsync(Guid gymId, DateTimeOffset at, string language, CancellationToken cancellationToken)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById((await tenancy.GetGymByIdAsync(gymId, cancellationToken))?.DefaultTimeZone ?? "Europe/Skopje");
        return TimeZoneInfo.ConvertTime(at, zone).ToString("d MMM", Culture(language));
    }

    public async Task<string> NameAsync(Guid gymId, Guid gymUserId, CancellationToken cancellationToken)
    {
        var gymUser = await tenancy.GetGymUserAsync(gymId, gymUserId, cancellationToken);
        var contact = gymUser is null ? null : await identity.GetContactAsync(gymUser.UserId, cancellationToken);
        return contact is null ? "" : $"{contact.FirstName} {contact.LastName}".Trim();
    }

    /// <summary>The recipient's language decides dates and words; every caller renders per recipient.</summary>
    public async Task<string> LanguageOfAsync(Guid gymId, Guid gymUserId, CancellationToken cancellationToken)
    {
        var gymUser = await tenancy.GetGymUserAsync(gymId, gymUserId, cancellationToken);
        var contact = gymUser is null ? null : await identity.GetContactAsync(gymUser.UserId, cancellationToken);
        return await LanguageAsync(gymId, contact?.PreferredLanguage, cancellationToken);
    }

    private async Task<string> LanguageAsync(Guid gymId, string? preferred, CancellationToken cancellationToken) =>
        preferred is "mk" or "en" ? preferred : (await tenancy.GetGymByIdAsync(gymId, cancellationToken))?.DefaultLanguage ?? "mk";

    private static CultureInfo Culture(string language) => CultureInfo.GetCultureInfo(language == "mk" ? "mk-MK" : "en-GB");
}
