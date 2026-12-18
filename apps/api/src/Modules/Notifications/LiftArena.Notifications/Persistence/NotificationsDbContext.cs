using LiftArena.Notifications.Domain;
using LiftArena.Notifications.Push;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LiftArena.Notifications.Persistence;

/// <summary>Notifications' own DbContext and schema (email delivery log now; notifications, deliveries, preferences in Phase 3).</summary>
internal sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options, ITenantContext tenant)
    : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "notifications";

    public DbSet<EmailMessage> EmailMessages => Set<EmailMessage>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<NotificationDelivery> Deliveries => Set<NotificationDelivery>();

    public DbSet<NotificationPreference> Preferences => Set<NotificationPreference>();

    public DbSet<PushDevice> PushDevices => Set<PushDevice>();

    public DbSet<PushTicket> PushTickets => Set<PushTicket>();

    public DbSet<Announcements.Announcement> Announcements => Set<Announcements.Announcement>();

    public DbSet<Announcements.AnnouncementRecipient> AnnouncementRecipients => Set<Announcements.AnnouncementRecipient>();

    public DbSet<Announcements.SavedAudience> SavedAudiences => Set<Announcements.SavedAudience>();

    protected override string Schema => SchemaName;
}

internal sealed class EmailMessageConfiguration : IEntityTypeConfiguration<EmailMessage>
{
    public void Configure(EntityTypeBuilder<EmailMessage> builder)
    {
        builder.ToTable("email_messages");
        builder.HasIndex(e => e.DedupeKey).IsUnique();
        builder.HasIndex(e => e.RecipientUserId);
        builder.HasIndex(e => new { e.ToAddress, e.SentAt }); // the per-recipient limit: recent emails to one address
        builder.Property(e => e.DedupeKey).HasMaxLength(300);
        builder.Property(e => e.ToAddress).HasMaxLength(320); // longest valid email address
        builder.Property(e => e.Template).HasMaxLength(50);
        builder.Property(e => e.Language).HasMaxLength(2).IsFixedLength();
        builder.Property(e => e.Subject).HasMaxLength(300);
        builder.Property(e => e.Status).HasMaxLength(20);
        builder.Property(e => e.Provider).HasMaxLength(20);
        builder.Property(e => e.ProviderReference).HasMaxLength(300);
        builder.Property(e => e.LastError).HasMaxLength(2000);
    }
}

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("notifications");
        builder.HasIndex(n => n.DedupeKey).IsUnique(); // event + person: a redelivered event writes nothing
        builder.HasIndex(n => new { n.UserId, n.Id }); // a person's inbox, newest first
        builder.HasIndex(n => n.CreatedAt); // cleanup
        builder.Property(n => n.Type).HasMaxLength(50);
        builder.Property(n => n.Category).HasMaxLength(30);
        builder.Property(n => n.Title).HasMaxLength(200);
        builder.Property(n => n.Body).HasMaxLength(1000);
        builder.Property(n => n.Link).HasMaxLength(200);
        builder.Property(n => n.DedupeKey).HasMaxLength(300);
    }
}

internal sealed class NotificationDeliveryConfiguration : IEntityTypeConfiguration<NotificationDelivery>
{
    public void Configure(EntityTypeBuilder<NotificationDelivery> builder)
    {
        builder.ToTable("notification_deliveries");
        builder.HasOne<Notification>().WithMany().HasForeignKey(d => d.NotificationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(d => new { d.NotificationId, d.Channel }).IsUnique(); // one delivery per channel
        builder.HasIndex(d => new { d.Status, d.NextAttemptAt }).HasFilter("status = 'Pending'"); // the senders' queue
        builder.Property(d => d.Channel).HasMaxLength(10);
        builder.Property(d => d.Status).HasMaxLength(10);
        builder.Property(d => d.SkipReason).HasMaxLength(50);
        builder.Property(d => d.LastError).HasMaxLength(2000);
        builder.Property(d => d.ProviderReference).HasMaxLength(300);
    }
}

internal sealed class NotificationPreferenceConfiguration : IEntityTypeConfiguration<NotificationPreference>
{
    public void Configure(EntityTypeBuilder<NotificationPreference> builder)
    {
        builder.ToTable("notification_preferences");
        builder.HasIndex(p => new { p.UserId, p.Category, p.Channel }).IsUnique();
        builder.Property(p => p.Category).HasMaxLength(30);
        builder.Property(p => p.Channel).HasMaxLength(10);
    }
}

internal sealed class PushDeviceConfiguration : IEntityTypeConfiguration<PushDevice>
{
    public void Configure(EntityTypeBuilder<PushDevice> builder)
    {
        builder.ToTable("push_devices");
        builder.HasIndex(d => d.Token).IsUnique();
        builder.HasIndex(d => d.UserId);
        builder.Property(d => d.Token).HasMaxLength(200);
        builder.Property(d => d.Platform).HasMaxLength(10);
    }
}

internal sealed class PushTicketConfiguration : IEntityTypeConfiguration<PushTicket>
{
    public void Configure(EntityTypeBuilder<PushTicket> builder)
    {
        builder.ToTable("push_tickets");
        builder.HasOne<PushDevice>().WithMany().HasForeignKey(t => t.DeviceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(t => t.CreatedAt).HasFilter("checked_at IS NULL"); // receipts still to check
        builder.Property(t => t.TicketRef).HasMaxLength(100);
    }
}

internal sealed class AnnouncementConfiguration : IEntityTypeConfiguration<Announcements.Announcement>
{
    public void Configure(EntityTypeBuilder<Announcements.Announcement> builder)
    {
        builder.ToTable("announcements");
        builder.Property(a => a.TitleMk).HasMaxLength(Announcements.Announcement.MaxTitle);
        builder.Property(a => a.TitleEn).HasMaxLength(Announcements.Announcement.MaxTitle);
        builder.Property(a => a.BodyMk).HasMaxLength(Announcements.Announcement.MaxBody);
        builder.Property(a => a.BodyEn).HasMaxLength(Announcements.Announcement.MaxBody);
        builder.Property(a => a.AudienceFilter).HasColumnType("jsonb");
        builder.HasIndex(a => a.ScheduledFor).HasFilter("sent_at IS NULL AND cancelled_at IS NULL"); // the minute job
    }
}

internal sealed class AnnouncementRecipientConfiguration : IEntityTypeConfiguration<Announcements.AnnouncementRecipient>
{
    public void Configure(EntityTypeBuilder<Announcements.AnnouncementRecipient> builder)
    {
        builder.ToTable("announcement_recipients");
        builder.HasKey(r => new { r.AnnouncementId, r.GymUserId });
        builder.HasOne<Announcements.Announcement>().WithMany().HasForeignKey(r => r.AnnouncementId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SavedAudienceConfiguration : IEntityTypeConfiguration<Announcements.SavedAudience>
{
    public void Configure(EntityTypeBuilder<Announcements.SavedAudience> builder)
    {
        builder.ToTable("saved_audiences");
        builder.Property(a => a.Name).HasMaxLength(Announcements.SavedAudience.MaxName);
        builder.Property(a => a.AudienceFilter).HasColumnType("jsonb");
        builder.HasIndex(a => new { a.TenantGymId, a.Name }).IsUnique();
    }
}
