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
