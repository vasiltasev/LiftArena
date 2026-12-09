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
        // Several intervals per day: the opening time tells them apart. Overlaps are checked in the domain (OpeningHours).
        builder.HasKey(h => new { h.LocationId, h.DayOfWeek, h.OpensTimeLocal });
        builder.Property(h => h.DayOfWeek).HasMaxLength(10);
    }
}

internal sealed class GymBrandingConfiguration : IEntityTypeConfiguration<GymBranding>
{
    public void Configure(EntityTypeBuilder<GymBranding> builder)
    {
        builder.ToTable("gym_brandings");
        builder.HasKey(b => b.GymId); // 1:1 with the gym
        builder.HasOne<Gym>().WithOne().HasForeignKey<GymBranding>(b => b.GymId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(b => b.PrimaryColor).HasMaxLength(7);
        builder.Property(b => b.SecondaryColor).HasMaxLength(7);
        builder.Property(b => b.AccentColor).HasMaxLength(7);
        builder.Property(b => b.FontFamily).HasMaxLength(40);
        builder.Property(b => b.LogoBlob).HasMaxLength(200);
        builder.Property(b => b.HeroBlob).HasMaxLength(200);
    }
}

internal sealed class GymSettingsConfiguration : IEntityTypeConfiguration<GymSettings>
{
    public void Configure(EntityTypeBuilder<GymSettings> builder)
    {
        builder.ToTable("gym_settings");
        builder.HasKey(s => s.GymId); // 1:1 with the gym
        builder.HasOne<Gym>().WithOne().HasForeignKey<GymSettings>(s => s.GymId).OnDelete(DeleteBehavior.Restrict);
    }
}
