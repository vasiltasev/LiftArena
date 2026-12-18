using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Notifications.Domain;

/// <summary>What a notification is about, for preferences and channels (CLAUDE.md Module 5 rules table).</summary>
internal enum NotificationCategory
{
    Bookings,
    WaitlistBooked,
    SpotToClaim,
    ClassCancelled,
    Reminders,
    AppointmentRequests,
    AppointmentUpdates,
    BookingBlocked,
    PaymentFailed,
    MembershipExpiring,
    TrainerChanges,
    StaffClasses,
    GymAccount,
    Messages,
    Announcements,
    Stock,
}

internal enum NotificationChannel
{
    Push,
    Email,
}

internal enum DeliveryStatus
{
    Pending,
    Sent,
    Failed,
    Skipped,
}

/// <summary>
/// One notification for one person (#164): always in their in-app inbox; push / email deliveries hang off it. Belongs
/// to the person, not a gym (their inbox spans gyms), so it isn't row-level-secured by gym: the endpoints read only the
/// signed-in person's rows. <see cref="DedupeKey"/> (event + person) makes a redelivered event a no-op.
/// </summary>
internal sealed class Notification : Entity, INotTenantScoped
{
    private Notification(Guid userId, Guid tenantGymId, string type, NotificationCategory category, string title, string body, string? link, string dedupeKey)
    {
        UserId = userId;
        TenantGymId = tenantGymId;
        Type = type;
        Category = category;
        Title = title;
        Body = body;
        Link = link;
        DedupeKey = dedupeKey;
    }

    public Guid UserId { get; private set; }

    /// <summary>The gym it's about (named like the outbox's column: no gym row-level security on a person's inbox).</summary>
    public Guid TenantGymId { get; private set; }

    public string Type { get; private set; }

    public NotificationCategory Category { get; private set; }

    public string Title { get; private set; }

    public string Body { get; private set; }

    /// <summary>Where tapping it leads in the apps, e.g. "class/{id}" or "appointments".</summary>
    public string? Link { get; private set; }

    public string DedupeKey { get; private set; }

    public DateTimeOffset? ReadAt { get; private set; }

    public static Notification Create(Guid userId, Guid gymId, string type, NotificationCategory category, string title, string body, string? link, string dedupeKey) =>
        new(userId, gymId, type, category, title, body, link, dedupeKey);

    public void MarkRead(DateTimeOffset at) => ReadAt ??= at;
}

/// <summary>A notification on one more channel (push, email): sent by its sender, skipped (preference, quiet hours), or failed.</summary>
internal sealed class NotificationDelivery : Entity, INotTenantScoped
{
    private NotificationDelivery(Guid notificationId, NotificationChannel channel)
    {
        NotificationId = notificationId;
        Channel = channel;
    }

    public Guid NotificationId { get; private set; }

    public NotificationChannel Channel { get; private set; }

    public DeliveryStatus Status { get; private set; } = DeliveryStatus.Pending;

    public string? SkipReason { get; private set; }

    public int Attempts { get; private set; }

    public string? LastError { get; private set; }

    /// <summary>Not before this moment (quiet hours, retry backoff).</summary>
    public DateTimeOffset NextAttemptAt { get; private set; }

    public DateTimeOffset? SentAt { get; private set; }

    public string? ProviderReference { get; private set; }

    public static NotificationDelivery For(Notification notification, NotificationChannel channel, DateTimeOffset notBefore) =>
        new(notification.Id, channel) { NextAttemptAt = notBefore };

    public void Skip(string reason)
    {
        Status = DeliveryStatus.Skipped;
        SkipReason = reason;
    }

    public void Sent(DateTimeOffset at, string? reference)
    {
        Status = DeliveryStatus.Sent;
        SentAt = at;
        ProviderReference = reference;
    }

    /// <summary>Retries with backoff (1, 2, 4… minutes, at most an hour); after 8 attempts it stays failed.</summary>
    public void Fail(string error, DateTimeOffset now)
    {
        Attempts++;
        LastError = error.Length > 2000 ? error[..2000] : error;
        Status = Attempts >= 8 ? DeliveryStatus.Failed : DeliveryStatus.Pending;
        NextAttemptAt = now.AddMinutes(Math.Min(60, Math.Pow(2, Attempts - 1)));
    }
}

/// <summary>A person turned a channel of a category off (or back on) (#165). No row = on (the default).</summary>
internal sealed class NotificationPreference : Entity, INotTenantScoped
{
    private NotificationPreference(Guid userId, NotificationCategory category, NotificationChannel channel)
    {
        UserId = userId;
        Category = category;
        Channel = channel;
    }

    public Guid UserId { get; private set; }

    public NotificationCategory Category { get; private set; }

    public NotificationChannel Channel { get; private set; }

    public bool Enabled { get; private set; } = true;

    public static NotificationPreference For(Guid userId, NotificationCategory category, NotificationChannel channel) => new(userId, category, channel);

    public void Set(bool enabled) => Enabled = enabled;
}
