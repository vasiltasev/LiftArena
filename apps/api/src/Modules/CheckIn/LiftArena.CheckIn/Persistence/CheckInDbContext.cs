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

    public DbSet<CheckInDevice> Devices => Set<CheckInDevice>();

    public DbSet<TimeClockEntry> TimeClock => Set<TimeClockEntry>();

    public DbSet<KioskPairingCode> PairingCodes => Set<KioskPairingCode>();

    protected override string Schema => SchemaName;

    /// <summary>Audited actions (#182) are saved with the change they describe.</summary>
    protected override bool WritesAuditLog => true;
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
        builder.Ignore(c => c.RemainingAfter);
        builder.HasIndex(c => new { c.LocationId, c.CheckedInAt }); // the desk feed and occupancy
        builder.HasIndex(c => new { c.GymUserId, c.CheckedInAt }); // re-entry today, a member's history
    }
}

internal sealed class CheckInDeviceConfiguration : IEntityTypeConfiguration<CheckInDevice>
{
    public void Configure(EntityTypeBuilder<CheckInDevice> builder)
    {
        builder.ToTable("checkin_devices");
        builder.Property(d => d.Name).HasMaxLength(100);
        builder.Property(d => d.TokenHash).HasMaxLength(64);
    }
}

internal sealed class KioskPairingCodeConfiguration : IEntityTypeConfiguration<KioskPairingCode>
{
    public void Configure(EntityTypeBuilder<KioskPairingCode> builder)
    {
        builder.ToTable("kiosk_pairing_codes");
        builder.HasKey(c => c.CodeHash);
        builder.Property(c => c.CodeHash).HasMaxLength(64);
        builder.HasIndex(c => c.DeviceId);
    }
}

internal sealed class TimeClockEntryConfiguration : IEntityTypeConfiguration<TimeClockEntry>
{
    public void Configure(EntityTypeBuilder<TimeClockEntry> builder)
    {
        builder.ToTable("time_clock_entries");
        builder.Property(e => e.Method).HasMaxLength(20);
        builder.Property(e => e.EditReason).HasMaxLength(500);
        builder.HasIndex(e => new { e.GymId, e.GymUserId, e.ClockInAt });
        builder.HasIndex(e => new { e.GymId, e.LocationId, e.ClockInAt });
    }
}
