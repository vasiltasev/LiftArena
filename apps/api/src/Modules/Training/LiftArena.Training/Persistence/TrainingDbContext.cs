using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Training.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LiftArena.Training.Persistence;

/// <summary>
/// The training schema (#183). Rows belong to a person, not a gym, so there is no row-level security by gym: every query
/// filters by the person, and trainers get in only through a checked assignment.
/// </summary>
internal sealed class TrainingDbContext(DbContextOptions<TrainingDbContext> options, ITenantContext tenant) : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "training";

    public DbSet<Exercise> Exercises => Set<Exercise>();

    public DbSet<Workout> Workouts => Set<Workout>();

    public DbSet<WorkoutExercise> WorkoutExercises => Set<WorkoutExercise>();

    public DbSet<WorkoutSet> Sets => Set<WorkoutSet>();

    public DbSet<BodyMeasurement> BodyMeasurements => Set<BodyMeasurement>();

    protected override string Schema => SchemaName;
}

internal sealed class ExerciseConfiguration : IEntityTypeConfiguration<Exercise>
{
    public void Configure(EntityTypeBuilder<Exercise> builder)
    {
        builder.ToTable("exercises");
        builder.Property(e => e.Name).HasMaxLength(Exercise.MaxNameLength);
        builder.Property(e => e.NameKey).HasMaxLength(Exercise.MaxNameLength);
        builder.HasIndex(e => new { e.UserId, e.NameKey }).IsUnique(); // one "bench press" per person, whatever the case
    }
}

internal sealed class WorkoutConfiguration : IEntityTypeConfiguration<Workout>
{
    public void Configure(EntityTypeBuilder<Workout> builder)
    {
        builder.ToTable("workouts");
        builder.Property(w => w.Notes).HasMaxLength(2000);
        builder.HasMany(w => w.Exercises).WithOne().HasForeignKey(e => e.WorkoutId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(w => w.Exercises).HasField("_exercises");

        // One open workout per person: the member and their trainer always log into the same one, even if both tap
        // "Start" at the same moment (the second insert fails and gets the first one back).
        builder.HasIndex(w => w.UserId).IsUnique().HasFilter("finished_at IS NULL").HasDatabaseName("ix_workouts_one_open");
        builder.HasIndex(w => new { w.UserId, w.Id }); // history, newest first by cursor
        builder.HasIndex(w => w.FinishedAt).HasFilter("finished_at IS NULL"); // the end-of-day job
    }
}

internal sealed class WorkoutExerciseConfiguration : IEntityTypeConfiguration<WorkoutExercise>
{
    public void Configure(EntityTypeBuilder<WorkoutExercise> builder)
    {
        builder.ToTable("workout_exercises");
        builder.Property(e => e.Notes).HasMaxLength(1000);
        builder.HasOne<Exercise>().WithMany().HasForeignKey(e => e.ExerciseId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(e => e.Sets).WithOne().HasForeignKey(s => s.WorkoutExerciseId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(e => e.Sets).HasField("_sets");
    }
}

internal sealed class WorkoutSetConfiguration : IEntityTypeConfiguration<WorkoutSet>
{
    public void Configure(EntityTypeBuilder<WorkoutSet> builder) => builder.ToTable("workout_sets");
}

internal sealed class BodyMeasurementConfiguration : IEntityTypeConfiguration<BodyMeasurement>
{
    public void Configure(EntityTypeBuilder<BodyMeasurement> builder)
    {
        builder.ToTable("body_measurements");
        builder.Property(m => m.Notes).HasMaxLength(500);
        builder.HasIndex(m => new { m.UserId, m.Date });
    }
}
