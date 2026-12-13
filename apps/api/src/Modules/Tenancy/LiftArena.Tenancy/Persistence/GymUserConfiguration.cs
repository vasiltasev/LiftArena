using LiftArena.Tenancy.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LiftArena.Tenancy.Persistence;

internal sealed class GymUserConfiguration : IEntityTypeConfiguration<GymUser>
{
    public void Configure(EntityTypeBuilder<GymUser> builder)
    {
        builder.ToTable("gym_users");

        // Same module, so a real foreign key. Restrict: gyms are cancelled, never deleted, and a delete must never
        // silently take members with it.
        builder.HasOne<Gym>().WithMany().HasForeignKey(g => g.GymId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(g => new { g.GymId, g.UserId }).IsUnique(); // one presence per person per gym

        builder.Property(g => g.Status).HasMaxLength(20);
        builder.Property(g => g.Notes).HasMaxLength(2000);

        builder.HasMany(g => g.Roles).WithOne().HasForeignKey(r => r.GymUserId);
        builder.HasMany(g => g.Locations).WithOne().HasForeignKey(l => l.GymUserId);
    }
}

internal sealed class GymUserRoleConfiguration : IEntityTypeConfiguration<GymUserRole>
{
    public void Configure(EntityTypeBuilder<GymUserRole> builder)
    {
        builder.ToTable("gym_user_roles");
        builder.HasKey(r => new { r.GymUserId, r.Role });
        builder.Property(r => r.Role).HasMaxLength(20);
    }
}

internal sealed class StaffLocationConfiguration : IEntityTypeConfiguration<StaffLocation>
{
    public void Configure(EntityTypeBuilder<StaffLocation> builder)
    {
        builder.ToTable("staff_locations");
        builder.HasKey(l => new { l.GymUserId, l.LocationId });
        builder.HasOne<Location>().WithMany().HasForeignKey(l => l.LocationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StaffInvitationConfiguration : IEntityTypeConfiguration<StaffInvitation>
{
    public void Configure(EntityTypeBuilder<StaffInvitation> builder)
    {
        builder.ToTable("staff_invitations");
        builder.HasOne<Gym>().WithMany().HasForeignKey(i => i.GymId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(i => i.Email).HasMaxLength(320);
        builder.Property(i => i.Role).HasMaxLength(20);

        // At most one open invitation per address per gym: inviting again replaces the old one (checked in code too).
        builder.HasIndex(i => new { i.GymId, i.Email }).IsUnique().HasFilter("accepted_at IS NULL AND cancelled_at IS NULL");

        builder.HasMany(i => i.Locations).WithOne().HasForeignKey(l => l.InvitationId);
    }
}

internal sealed class StaffInvitationLocationConfiguration : IEntityTypeConfiguration<StaffInvitationLocation>
{
    public void Configure(EntityTypeBuilder<StaffInvitationLocation> builder)
    {
        builder.ToTable("staff_invitation_locations");
        builder.HasKey(l => new { l.InvitationId, l.LocationId });
        builder.HasOne<Location>().WithMany().HasForeignKey(l => l.LocationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StaffProfileConfiguration : IEntityTypeConfiguration<StaffProfile>
{
    public void Configure(EntityTypeBuilder<StaffProfile> builder)
    {
        builder.ToTable("staff_profiles");
        builder.HasKey(p => p.GymUserId);
        builder.HasOne<GymUser>().WithOne().HasForeignKey<StaffProfile>(p => p.GymUserId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(p => p.Bio).HasMaxLength(1000);
        builder.Property(p => p.IsBookable).HasDefaultValue(true);
    }
}
