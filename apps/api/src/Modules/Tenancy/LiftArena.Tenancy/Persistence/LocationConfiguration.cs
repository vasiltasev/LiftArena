using LiftArena.Tenancy.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LiftArena.Tenancy.Persistence;

internal sealed class LocationConfiguration : IEntityTypeConfiguration<Location>
{
    public void Configure(EntityTypeBuilder<Location> builder)
    {
        builder.ToTable("locations");
        builder.HasOne<Gym>().WithMany().HasForeignKey(l => l.GymId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => l.GymId);
        builder.Property(l => l.Name).HasMaxLength(100);
        builder.Property(l => l.Address).HasMaxLength(200);
        builder.Property(l => l.City).HasMaxLength(100);
        builder.Property(l => l.TimeZone).HasMaxLength(64);
        builder.HasMany(l => l.Hours).WithOne().HasForeignKey(h => h.LocationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class LocationHoursConfiguration : IEntityTypeConfiguration<LocationHours>
{
    public void Configure(EntityTypeBuilder<LocationHours> builder)
    {
        builder.ToTable("location_hours");
        builder.HasKey(h => new { h.LocationId, h.DayOfWeek });
        builder.Property(h => h.DayOfWeek).HasMaxLength(10);
        builder.ToTable(t => t.HasCheckConstraint("ck_location_hours_opens_before_closes", "opens_time_local < closes_time_local"));
    }
}
