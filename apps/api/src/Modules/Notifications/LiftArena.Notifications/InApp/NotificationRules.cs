using LiftArena.Notifications.Domain;

namespace LiftArena.Notifications.InApp;

/// <param name="Push">Sent as a push message (#168).</param>
/// <param name="Email">Sent as an email (#166).</param>
/// <param name="CanTurnOff">Shown in the person's settings (#165); the others are always sent.</param>
/// <param name="Urgent">Ignores quiet hours (#165).</param>
internal sealed record CategoryRule(bool Push, bool Email, bool CanTurnOff, bool Urgent);

/// <summary>
/// The one rules table (CLAUDE.md Module 5, without SMS): per category, which channels besides the in-app inbox, and
/// whether people may turn it off. Every notification is in the inbox regardless.
/// </summary>
internal static class NotificationRules
{
    public static readonly IReadOnlyDictionary<NotificationCategory, CategoryRule> Categories = new Dictionary<NotificationCategory, CategoryRule>
    {
        [NotificationCategory.Bookings] = new(Push: true, Email: false, CanTurnOff: true, Urgent: false),
        [NotificationCategory.WaitlistBooked] = new(Push: true, Email: true, CanTurnOff: false, Urgent: false),
        [NotificationCategory.SpotToClaim] = new(Push: true, Email: false, CanTurnOff: true, Urgent: false),
        [NotificationCategory.ClassCancelled] = new(Push: true, Email: true, CanTurnOff: false, Urgent: true),
        [NotificationCategory.Reminders] = new(Push: true, Email: false, CanTurnOff: true, Urgent: false),
        [NotificationCategory.AppointmentRequests] = new(Push: true, Email: false, CanTurnOff: true, Urgent: false),
        [NotificationCategory.AppointmentUpdates] = new(Push: true, Email: true, CanTurnOff: false, Urgent: false),
        [NotificationCategory.BookingBlocked] = new(Push: false, Email: true, CanTurnOff: false, Urgent: false),
        [NotificationCategory.PaymentFailed] = new(Push: true, Email: true, CanTurnOff: false, Urgent: true),
        [NotificationCategory.MembershipExpiring] = new(Push: true, Email: true, CanTurnOff: true, Urgent: false),
        [NotificationCategory.TrainerChanges] = new(Push: true, Email: false, CanTurnOff: true, Urgent: false),
        [NotificationCategory.StaffClasses] = new(Push: true, Email: false, CanTurnOff: true, Urgent: false),
        [NotificationCategory.GymAccount] = new(Push: false, Email: true, CanTurnOff: false, Urgent: false),
        [NotificationCategory.Messages] = new(Push: true, Email: false, CanTurnOff: true, Urgent: false),
        [NotificationCategory.Announcements] = new(Push: true, Email: false, CanTurnOff: true, Urgent: false), // email per announcement
        [NotificationCategory.Stock] = new(Push: true, Email: false, CanTurnOff: true, Urgent: false),
    };

    public static IEnumerable<NotificationChannel> Channels(NotificationCategory category)
    {
        var rule = Categories[category];
        if (rule.Push)
        {
            yield return NotificationChannel.Push;
        }

        if (rule.Email)
        {
            yield return NotificationChannel.Email;
        }
    }
}
