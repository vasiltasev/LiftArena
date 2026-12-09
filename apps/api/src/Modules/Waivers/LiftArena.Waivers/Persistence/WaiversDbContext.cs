using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Waivers.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LiftArena.Waivers.Persistence;

internal sealed class WaiversDbContext(DbContextOptions<WaiversDbContext> options, ITenantContext tenant) : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "waivers";

    public DbSet<WaiverTemplate> Templates => Set<WaiverTemplate>();

    public DbSet<SignedWaiver> Signatures => Set<SignedWaiver>();

    protected override string Schema => SchemaName;
}

internal sealed class WaiverTemplateConfiguration : IEntityTypeConfiguration<WaiverTemplate>
{
    public void Configure(EntityTypeBuilder<WaiverTemplate> builder)
    {
        builder.ToTable("waiver_templates");
        builder.Property(t => t.Title).HasMaxLength(200);
        builder.Property(t => t.Body).HasMaxLength(20000);
        builder.HasIndex(t => new { t.GymId, t.Version }).IsUnique().HasFilter("published_at IS NOT NULL"); // versions are unique per gym
        builder.HasIndex(t => t.GymId).IsUnique().HasFilter("published_at IS NULL").HasDatabaseName("ix_waiver_templates_one_draft"); // one draft per gym
    }
}

internal sealed class SignedWaiverConfiguration : IEntityTypeConfiguration<SignedWaiver>
{
    public void Configure(EntityTypeBuilder<SignedWaiver> builder)
    {
        builder.ToTable("signed_waivers");
        builder.HasOne<WaiverTemplate>().WithMany().HasForeignKey(s => s.WaiverTemplateId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(s => new { s.GymUserId, s.Version }).IsUnique(); // one signature per person per version
        builder.Property(s => s.SignedName).HasMaxLength(200);
        builder.Property(s => s.GuardianName).HasMaxLength(200);
        builder.Property(s => s.ContentHash).HasMaxLength(64);
        builder.Property(s => s.IpAddress).HasMaxLength(64);
        builder.Property(s => s.SignatureBlob).HasMaxLength(300);
        builder.Property(s => s.GuardianSignatureBlob).HasMaxLength(300);
        builder.Property(s => s.PdfBlob).HasMaxLength(300);
    }
}
