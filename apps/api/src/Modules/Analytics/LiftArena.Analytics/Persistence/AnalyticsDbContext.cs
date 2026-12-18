using LiftArena.Analytics.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Analytics.Persistence;

internal sealed class AnalyticsDbContext(DbContextOptions<AnalyticsDbContext> options, ITenantContext tenant) : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "analytics";

    public DbSet<DailyGymStats> Daily => Set<DailyGymStats>();

    public DbSet<HourlyAttendance> Hourly => Set<HourlyAttendance>();

    public DbSet<DailyBreakdown> Breakdowns => Set<DailyBreakdown>();

    protected override string Schema => SchemaName;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<DailyGymStats>(e =>
        {
            e.ToTable("daily_gym_stats");
            e.HasIndex(x => new { x.GymId, x.LocationId, x.Date }).IsUnique().AreNullsDistinct(false);
        });
        modelBuilder.Entity<HourlyAttendance>(e =>
        {
            e.ToTable("hourly_attendance");
            e.HasIndex(x => new { x.GymId, x.LocationId, x.Date, x.Hour }).IsUnique();
        });
        modelBuilder.Entity<DailyBreakdown>(e =>
        {
            e.ToTable("daily_breakdowns");
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Label).HasMaxLength(200);
            e.HasIndex(x => new { x.GymId, x.Kind, x.Date });
        });
    }
}
