using LiftArena.Tenancy.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LiftArena.Tenancy.Persistence;

/// <summary>Table "tenancy.gyms". Names become snake_case by convention; only rules specific to gyms are here.</summary>
internal sealed class GymConfiguration : IEntityTypeConfiguration<Gym>
{
    public void Configure(EntityTypeBuilder<Gym> builder)
    {
        builder.ToTable("gyms");

        builder.Property(g => g.Slug).HasMaxLength(50);
        builder.HasIndex(g => g.Slug).IsUnique(); // the public address /g/{slug}

        builder.Property(g => g.Name).HasMaxLength(100);
        builder.Property(g => g.Tagline).HasMaxLength(200);
        builder.Property(g => g.Status).HasMaxLength(20);

        // Database defaults fill gyms created before #22 (and rows written by plain SQL, e.g. test setup).
        builder.Property(g => g.DefaultTimeZone).HasMaxLength(64).HasDefaultValue(Gym.SkopjeTimeZone);
        builder.Property(g => g.Currency).HasMaxLength(3).IsFixedLength().HasDefaultValue(Gym.DefaultCurrency);
        builder.Property(g => g.DefaultLanguage).HasMaxLength(2).HasDefaultValue("mk");
    }
}
