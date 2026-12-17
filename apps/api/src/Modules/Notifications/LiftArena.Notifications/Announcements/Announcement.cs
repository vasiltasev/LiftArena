using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Notifications.Announcements;

/// <summary>
/// A message from the gym to a chosen audience (#187). Written in Macedonian and / or English (each person gets theirs,
/// falling back to the one written). In-app + push always, email optional. Sent at once or at <see cref="ScheduledFor"/>;
/// the people it reached are saved at send time (<see cref="AnnouncementRecipient"/>).
/// </summary>
internal sealed class Announcement : Entity, INotTenantScoped
{
    public const int MaxTitle = 120;
    public const int MaxBody = 2000;

    private Announcement(Guid tenantGymId) => TenantGymId = tenantGymId;

    /// <summary>
    /// The gym. Not gym_id with row-level security (like notifications): the minute job finds due announcements of every
    /// gym; endpoints filter by the request's gym themselves.
    /// </summary>
    public Guid TenantGymId { get; private set; }

    public string? TitleMk { get; private set; }

    public string? BodyMk { get; private set; }

    public string? TitleEn { get; private set; }

    public string? BodyEn { get; private set; }

    /// <summary>The audience filter as JSON (jsonb): kept so a scheduled announcement uses the audience as it is when sent.</summary>
    public string AudienceFilter { get; private set; } = "{}";

    public bool SendEmail { get; private set; }

    public DateTimeOffset ScheduledFor { get; private set; }

    public DateTimeOffset? SentAt { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public int? RecipientCount { get; private set; }

    public Guid CreatedByGymUserId { get; private set; }

    public static Announcement Create(
        Guid gymId, string? titleMk, string? bodyMk, string? titleEn, string? bodyEn, string audienceFilter, bool sendEmail, DateTimeOffset scheduledFor,
        Guid createdBy) => new(gymId)
    {
        TitleMk = Clean(titleMk), BodyMk = Clean(bodyMk), TitleEn = Clean(titleEn), BodyEn = Clean(bodyEn),
        AudienceFilter = audienceFilter, SendEmail = sendEmail, ScheduledFor = scheduledFor, CreatedByGymUserId = createdBy,
    };

    /// <summary>The text in the person's language, or the one written when only one is.</summary>
    public (string Title, string Body) TextFor(string language) =>
        language == "mk" && TitleMk is not null ? (TitleMk, BodyMk ?? "")
        : language == "en" && TitleEn is not null ? (TitleEn, BodyEn ?? "")
        : TitleMk is not null ? (TitleMk, BodyMk ?? "") : (TitleEn ?? "", BodyEn ?? "");

    public void Sent(int recipients, DateTimeOffset at)
    {
        SentAt = at;
        RecipientCount = recipients;
    }

    public void Cancel(DateTimeOffset at) => CancelledAt ??= at;

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

/// <summary>Who an announcement reached, saved when it was sent (#187).</summary>
internal sealed class AnnouncementRecipient : Audited, INotTenantScoped
{
    public AnnouncementRecipient(Guid tenantGymId, Guid announcementId, Guid gymUserId)
    {
        TenantGymId = tenantGymId;
        AnnouncementId = announcementId;
        GymUserId = gymUserId;
    }

    public Guid TenantGymId { get; private set; }

    public Guid AnnouncementId { get; private set; }

    public Guid GymUserId { get; private set; }
}
