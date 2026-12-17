using LiftArena.Messaging.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LiftArena.Messaging.Persistence;

internal sealed class MessagingDbContext(DbContextOptions<MessagingDbContext> options, ITenantContext tenant) : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "messaging";

    public DbSet<Conversation> Conversations => Set<Conversation>();

    public DbSet<Message> Messages => Set<Message>();

    protected override string Schema => SchemaName;
}

internal sealed class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> builder)
    {
        builder.ToTable("conversations");
        builder.Property(c => c.LastMessagePreview).HasMaxLength(Conversation.PreviewLength + 1);
        builder.Property(c => c.ReportReason).HasMaxLength(500);

        // One conversation per member and side; NULLS NOT DISTINCT makes "the gym inbox" (no staff) count as one side too.
        builder.HasIndex(c => new { c.GymId, c.MemberGymUserId, c.StaffGymUserId }).IsUnique().AreNullsDistinct(false);
        builder.HasIndex(c => new { c.GymId, c.Type, c.LastMessageAt }); // the shared inbox, newest first
    }
}

internal sealed class MessageConfiguration : IEntityTypeConfiguration<Message>
{
    public void Configure(EntityTypeBuilder<Message> builder)
    {
        builder.ToTable("messages");
        builder.Property(m => m.Body).HasMaxLength(Message.MaxLength);
        builder.HasOne<Conversation>().WithMany().HasForeignKey(m => m.ConversationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(m => new { m.ConversationId, m.Id }); // a conversation's messages by cursor
        builder.HasIndex(m => m.SenderUserId); // account deletion
    }
}
