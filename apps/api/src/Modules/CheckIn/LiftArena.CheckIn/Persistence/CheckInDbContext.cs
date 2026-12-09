using LiftArena.CheckIn.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LiftArena.CheckIn.Persistence;

internal sealed class CheckInDbContext(DbContextOptions<CheckInDbContext> options, ITenantContext tenant) : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "checkin";

    public DbSet<CheckInCredential> Credentials => Set<CheckInCredential>();

    public DbSet<CheckInRecord> CheckIns => Set<CheckInRecord>();

    protected override string Schema => SchemaName;
}

internal sealed class CheckInCredentialConfiguration : IEntityTypeConfiguration<CheckInCredential>
{
    public void Configure(EntityTypeBuilder<CheckInCredential> builder)
    {
        builder.ToTable("checkin_credentials");
        builder.HasKey(c => c.GymUserId);
    }
}

internal sealed class CheckInRecordConfiguration : IEntityTypeConfiguration<CheckInRecord>
{
    public void Configure(EntityTypeBuilder<CheckInRecord> builder)
    {
        builder.ToTable("check_ins");
        builder.HasIndex(c => new { c.LocationId, c.CheckedInAt }); // the desk feed and occupancy
        builder.HasIndex(c => new { c.GymUserId, c.CheckedInAt }); // re-entry today, a member's history
    }
}
