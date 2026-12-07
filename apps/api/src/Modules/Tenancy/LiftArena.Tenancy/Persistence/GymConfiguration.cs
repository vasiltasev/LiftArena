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
    }
}
