using LiftArena.Notifications.Domain;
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
