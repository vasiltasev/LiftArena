using LiftArena.Scheduling.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LiftArena.Scheduling.Persistence;

internal sealed class SchedulingDbContext(DbContextOptions<SchedulingDbContext> options, ITenantContext tenant) : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "scheduling";

    public DbSet<Space> Spaces => Set<Space>();

    public DbSet<ClassType> ClassTypes => Set<ClassType>();

    public DbSet<StaffService> ServiceProviders => Set<StaffService>();

    public DbSet<StaffAvailability> Availability => Set<StaffAvailability>();

    public DbSet<ClassSchedule> ClassSchedules => Set<ClassSchedule>();

    public DbSet<ClassSession> ClassSessions => Set<ClassSession>();

    public DbSet<ClassBooking> ClassBookings => Set<ClassBooking>();

    public DbSet<BookingRestriction> BookingRestrictions => Set<BookingRestriction>();

    public DbSet<WaitlistEntry> Waitlist => Set<WaitlistEntry>();

    public DbSet<Appointment> Appointments => Set<Appointment>();

    public DbSet<FacilitySlot> FacilitySlots => Set<FacilitySlot>();

    public DbSet<FacilityBooking> FacilityBookings => Set<FacilityBooking>();

    public DbSet<AppointmentSeries> AppointmentSeries => Set<AppointmentSeries>();

    protected override string Schema => SchemaName;

    /// <summary>Audited actions (#182) are saved with the change they describe.</summary>
    protected override bool WritesAuditLog => true;
}

internal sealed class SpaceConfiguration : IEntityTypeConfiguration<Space>
{
    public void Configure(EntityTypeBuilder<Space> builder)
    {
        builder.ToTable("spaces");
        builder.Property(s => s.Name).HasMaxLength(80);
        builder.HasIndex(s => new { s.GymId, s.LocationId }); // a location's spaces
    }
}

internal sealed class ClassTypeConfiguration : IEntityTypeConfiguration<ClassType>
{
    public void Configure(EntityTypeBuilder<ClassType> builder)
    {
        builder.ToTable("class_types");
        builder.Property(t => t.Name).HasMaxLength(80);
        builder.Property(t => t.Description).HasMaxLength(1000);
        builder.Property(t => t.Color).HasMaxLength(7);
        builder.Property(t => t.ImageBlob).HasMaxLength(300);
        builder.HasIndex(t => new { t.GymId, t.ServiceId }); // "is this service in use?"
    }
}

internal sealed class StaffServiceConfiguration : IEntityTypeConfiguration<StaffService>
{
    public void Configure(EntityTypeBuilder<StaffService> builder)
    {
        builder.ToTable("service_providers");
        builder.HasKey(p => new { p.ServiceId, p.GymUserId });
        builder.HasIndex(p => new { p.GymId, p.GymUserId }); // "what does this person offer?"
    }
}

internal sealed class StaffAvailabilityConfiguration : IEntityTypeConfiguration<StaffAvailability>
{
    public void Configure(EntityTypeBuilder<StaffAvailability> builder)
    {
        builder.ToTable("staff_availability");
        builder.HasIndex(a => new { a.GymId, a.GymUserId });
    }
}

internal sealed class ClassScheduleConfiguration : IEntityTypeConfiguration<ClassSchedule>
{
    public void Configure(EntityTypeBuilder<ClassSchedule> builder)
    {
        builder.ToTable("class_schedules");
        builder.Ignore(s => s.Days);
        builder.HasIndex(s => new { s.GymId, s.LocationId });
    }
}

/// <summary>The space exclusion constraint (btree_gist) is added in the migration's SQL: EF has no API for it.</summary>
internal sealed class ClassSessionConfiguration : IEntityTypeConfiguration<ClassSession>
{
    public void Configure(EntityTypeBuilder<ClassSession> builder)
    {
        builder.ToTable("class_sessions");
        builder.Property(s => s.CancellationReason).HasMaxLength(500);
        builder.HasIndex(s => new { s.ScheduleId, s.StartsAt }).IsUnique().HasFilter("schedule_id IS NOT NULL"); // the job may run twice
        builder.HasIndex(s => new { s.GymId, s.LocationId, s.StartsAt });
    }
}

internal sealed class ClassBookingConfiguration : IEntityTypeConfiguration<ClassBooking>
{
    public void Configure(EntityTypeBuilder<ClassBooking> builder)
    {
        builder.ToTable("class_bookings");
        builder.HasOne<ClassSession>().WithMany().HasForeignKey(b => b.ClassSessionId).OnDelete(DeleteBehavior.Restrict);
        // One active booking per person per class; cancelled ones don't count, so booking again after cancelling works.
        builder.HasIndex(b => new { b.ClassSessionId, b.GymUserId }).IsUnique().HasFilter("status = 'Booked'");
        builder.HasIndex(b => new { b.GymId, b.GymUserId });
    }
}

internal sealed class BookingRestrictionConfiguration : IEntityTypeConfiguration<BookingRestriction>
{
    public void Configure(EntityTypeBuilder<BookingRestriction> builder)
    {
        builder.ToTable("booking_restrictions");
        builder.Property(r => r.Reason).HasMaxLength(200);
        builder.Property(r => r.LiftReason).HasMaxLength(500);
        builder.HasIndex(r => new { r.GymId, r.GymUserId });
    }
}

internal sealed class WaitlistEntryConfiguration : IEntityTypeConfiguration<WaitlistEntry>
{
    public void Configure(EntityTypeBuilder<WaitlistEntry> builder)
    {
        builder.ToTable("waitlist_entries");
        builder.HasOne<ClassSession>().WithMany().HasForeignKey(e => e.ClassSessionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.ClassSessionId, e.GymUserId }).IsUnique().HasFilter("status = 'Waiting'"); // one place per person
        builder.HasIndex(e => new { e.ClassSessionId, e.JoinedAt });
    }
}

/// <summary>The provider exclusion constraint (btree_gist) is added in the migration's SQL, like the space one.</summary>
internal sealed class AppointmentConfiguration : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> builder)
    {
        builder.ToTable("appointments");
        builder.Property(a => a.Notes).HasMaxLength(500);
        builder.Property(a => a.CancellationReason).HasMaxLength(500);
        builder.HasIndex(a => new { a.GymId, a.ProviderGymUserId, a.StartsAt });
        builder.HasIndex(a => new { a.GymId, a.MemberGymUserId, a.StartsAt });
        builder.HasIndex(a => a.RespondBy).HasFilter("status = 'Requested'"); // the expiry job
        builder.HasOne<AppointmentSeries>().WithMany().HasForeignKey(a => a.SeriesId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class FacilitySlotConfiguration : IEntityTypeConfiguration<FacilitySlot>
{
    public void Configure(EntityTypeBuilder<FacilitySlot> builder)
    {
        builder.ToTable("facility_slots");
        builder.HasIndex(s => new { s.SpaceId, s.StartsAt }).IsUnique(); // one counter per slot, created by whoever books first
    }
}

internal sealed class FacilityBookingConfiguration : IEntityTypeConfiguration<FacilityBooking>
{
    public void Configure(EntityTypeBuilder<FacilityBooking> builder)
    {
        builder.ToTable("facility_bookings");
        builder.HasOne<FacilitySlot>().WithMany().HasForeignKey(b => b.SlotId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(b => new { b.SlotId, b.GymUserId }).IsUnique().HasFilter("status = 'Booked'"); // one place per person per slot
        builder.HasIndex(b => new { b.GymId, b.GymUserId, b.StartsAt });
        builder.HasIndex(b => new { b.SpaceId, b.StartsAt });
    }
}

internal sealed class AppointmentSeriesConfiguration : IEntityTypeConfiguration<AppointmentSeries>
{
    public void Configure(EntityTypeBuilder<AppointmentSeries> builder)
    {
        builder.ToTable("appointment_series");
        builder.HasIndex(s => s.MemberGymUserId);
    }
}
