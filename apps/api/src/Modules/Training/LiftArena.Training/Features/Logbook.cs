using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Domain;
using LiftArena.Training.Domain;
using LiftArena.Training.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LiftArena.Training.Features;

internal sealed record ExerciseResponse(Guid Id, string Name, bool Archived);

/// <param name="WeightKg">Kilograms with up to 3 decimals (stored as grams).</param>
/// <param name="CanEdit">Whether the caller may change or delete this set (a trainer only their own entries).</param>
internal sealed record SetResponse(Guid Id, int SetNumber, int Reps, decimal WeightKg, Guid LoggedByUserId, string LoggedByName, bool CanEdit);

internal sealed record LastTimeSet(int Reps, decimal WeightKg);

/// <param name="LastTime">The sets of this exercise in the person's previous workout that had it ("last time" hint).</param>
internal sealed record WorkoutExerciseResponse(
    Guid Id, Guid ExerciseId, string Name, int Order, IReadOnlyList<SetResponse> Sets, DateOnly? LastTimeDate, IReadOnlyList<LastTimeSet> LastTime);

internal sealed record WorkoutResponse(
    Guid Id, Guid UserId, Guid GymId, DateOnly Date, string TrainingMode, Guid? TrainerGymUserId, DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt, string? Notes, IReadOnlyList<WorkoutExerciseResponse> Exercises);

/// <param name="ExerciseNames">The exercises done, in order (for the history list).</param>
internal sealed record WorkoutSummary(
    Guid Id, DateOnly Date, Guid GymId, string TrainingMode, DateTimeOffset? FinishedAt, int SetCount, IReadOnlyList<string> ExerciseNames);

internal sealed record WorkoutPage(IReadOnlyList<WorkoutSummary> Items, Guid? NextCursor);

/// <summary>A day with a workout, for the calendar (#204).</summary>
internal sealed record WorkoutDay(DateOnly Date, Guid WorkoutId);

internal sealed record ProgressPoint(DateOnly Date, decimal HeaviestKg, decimal EstimatedOneRepMaxKg, decimal VolumeKg);

/// <param name="HeaviestKg">Personal record: the heaviest weight lifted (any reps). Null before the first set.</param>
/// <param name="EstimatedOneRepMaxKg">Personal record: the best estimated one-rep max (Epley formula).</param>
internal sealed record ProgressResponse(Guid ExerciseId, string Name, decimal? HeaviestKg, decimal? EstimatedOneRepMaxKg, IReadOnlyList<ProgressPoint> Points);

internal sealed record CreateExerciseRequest(string Name);

internal sealed record AddWorkoutExerciseRequest(Guid ExerciseId);

/// <summary>Both empty = copy the previous set of this exercise ("+ Add set").</summary>
internal sealed record SetRequest(int? Reps, decimal? WeightKg);

/// <summary>
/// Who is writing in whose logbook (#183). The member writes in their own; a trainer writes in the member's while the
/// member is assigned to them, and may change only what they entered themselves.
/// </summary>
internal sealed record Logger(Guid OwnerUserId, Guid ActorUserId, Guid? TrainerGymUserId = null, TrainingMode Mode = TrainingMode.Solo)
{
    public bool IsTrainer => TrainerGymUserId is not null;

    public bool CanEdit(WorkoutSet set) => !IsTrainer || set.LoggedByUserId == ActorUserId;
}

/// <summary>The logbook's operations, shared by the member's own endpoints and the trainer's (#183).</summary>
internal sealed class Logbook(TrainingDbContext db, IIdentityApi identity, TimeProvider clock)
{
    public const int MaxReps = 1000;
    public const decimal MaxWeightKg = 1000;

    public async Task<List<ExerciseResponse>> ExercisesAsync(Guid userId, string? search, bool includeArchived, CancellationToken cancellationToken)
    {
        var query = db.Exercises.AsNoTracking().Where(e => e.UserId == userId);
        if (!includeArchived)
        {
            query = query.Where(e => e.ArchivedAt == null);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var key = Exercise.KeyOf(search);
            query = query.Where(e => e.NameKey.Contains(key));
        }

        return [.. (await query.ToListAsync(cancellationToken))
            .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(e => new ExerciseResponse(e.Id, e.Name, e.ArchivedAt is not null))];
    }

    /// <summary>Creates an exercise in the person's list; an existing one with that name is a conflict.</summary>
    public async Task<Result<Exercise>> CreateExerciseAsync(Logger who, string name, CancellationToken cancellationToken)
    {
        var key = Exercise.KeyOf(name);
        if (await db.Exercises.AnyAsync(e => e.UserId == who.OwnerUserId && e.NameKey == key, cancellationToken))
        {
            return TrainingErrors.ExerciseNameTaken;
        }

        var exercise = Exercise.Create(who.OwnerUserId, name, who.ActorUserId);
        db.Exercises.Add(exercise);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return TrainingErrors.ExerciseNameTaken; // created at the same moment by the member and their trainer
        }

        return exercise;
    }

    public async Task<WorkoutPage> HistoryAsync(Guid userId, Guid? cursor, int? limit, CancellationToken cancellationToken)
    {
        var take = Math.Clamp(limit ?? 20, 1, 50);
        var rows = await db.Workouts.AsNoTracking()
            .Where(w => w.UserId == userId && (cursor == null || w.Id.CompareTo(cursor.Value) < 0))
            .OrderByDescending(w => w.Id).Take(take + 1)
            .Include(w => w.Exercises).ThenInclude(e => e.Sets)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);
        var page = rows.Take(take).ToList();
        var exerciseIds = page.SelectMany(w => w.Exercises).Select(e => e.ExerciseId).Distinct().ToList();
        var names = await db.Exercises.AsNoTracking().Where(e => exerciseIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Name, cancellationToken);
        var items = page.Select(w => new WorkoutSummary(
            w.Id, w.Date, w.TenantGymId, w.TrainingMode.ToString(), w.FinishedAt, w.Exercises.Sum(e => e.Sets.Count),
            [.. w.Exercises.OrderBy(e => e.Order).Select(e => names.GetValueOrDefault(e.ExerciseId, ""))])).ToList();
        return new WorkoutPage(items, rows.Count > take ? page[^1].Id : null);
    }

    /// <summary>Workouts between two dates (both included), oldest first: the calendar marks those days.</summary>
    public async Task<List<WorkoutDay>> DaysAsync(Guid userId, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        await db.Workouts.AsNoTracking().Where(w => w.UserId == userId && w.Date >= from && w.Date <= to)
            .OrderBy(w => w.Date).ThenBy(w => w.Id).Select(w => new WorkoutDay(w.Date, w.Id)).ToListAsync(cancellationToken);

    public Task<Workout?> OpenAsync(Guid userId, CancellationToken cancellationToken) =>
        Full().FirstOrDefaultAsync(w => w.UserId == userId && w.FinishedAt == null, cancellationToken);

    public Task<Workout?> FindAsync(Guid userId, Guid workoutId, CancellationToken cancellationToken) =>
        Full().FirstOrDefaultAsync(w => w.UserId == userId && w.Id == workoutId, cancellationToken);

    /// <summary>
    /// Starts a workout, or returns the open one (the member and their trainer share it). Two starts at the same moment:
    /// the partial unique index lets one insert win; the other reads that one back.
    /// </summary>
    public async Task<(Workout Workout, bool Created)> StartAsync(Logger who, Guid gymId, string timeZone, CancellationToken cancellationToken)
    {
        if (await OpenAsync(who.OwnerUserId, cancellationToken) is { } open)
        {
            return (await JoinAsync(open, who, cancellationToken), false);
        }

        var now = clock.GetUtcNow();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone);
        var workout = Workout.Start(who.OwnerUserId, gymId, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime), who.ActorUserId, now);
        if (who.TrainerGymUserId is { } trainer)
        {
            workout.WithTrainer(trainer, who.Mode);
        }

        db.Workouts.Add(workout);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return (workout, true);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            var winner = await OpenAsync(who.OwnerUserId, cancellationToken) ?? throw new InvalidOperationException("The open workout vanished.", ex);
            return (await JoinAsync(winner, who, cancellationToken), false);
        }
    }

    /// <summary>A trainer joining marks the workout as trained with them.</summary>
    private async Task<Workout> JoinAsync(Workout workout, Logger who, CancellationToken cancellationToken)
    {
        if (who.TrainerGymUserId is { } trainer && workout.TrainerGymUserId != trainer)
        {
            workout.WithTrainer(trainer, who.Mode);
            await db.SaveChangesAsync(cancellationToken);
        }

        return workout;
    }

    public async Task<Result<Workout>> AddExerciseAsync(Logger who, Guid workoutId, Guid exerciseId, CancellationToken cancellationToken)
    {
        if (await WritableAsync(who, workoutId, cancellationToken) is not { } workout)
        {
            return TrainingErrors.WorkoutNotFound;
        }

        var exercise = await db.Exercises.FirstOrDefaultAsync(e => e.Id == exerciseId && e.UserId == who.OwnerUserId, cancellationToken);
        if (exercise is null)
        {
            return TrainingErrors.ExerciseNotFound;
        }

        if (exercise.ArchivedAt is not null)
        {
            return TrainingErrors.ExerciseArchived;
        }

        if (workout.Exercises.All(e => e.ExerciseId != exerciseId)) // adding it twice just returns the workout
        {
            db.WorkoutExercises.Add(workout.Add(exerciseId, who.ActorUserId));
            await JoinAsync(workout, who, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        return workout;
    }

    public async Task<Result<Workout>> AddSetAsync(Logger who, Guid workoutExerciseId, SetRequest request, CancellationToken cancellationToken)
    {
        var item = await db.WorkoutExercises.Include(e => e.Sets).FirstOrDefaultAsync(e => e.Id == workoutExerciseId, cancellationToken);
        if (item is null || await WritableAsync(who, item.WorkoutId, cancellationToken) is not { } workout)
        {
            return TrainingErrors.WorkoutNotFound;
        }

        int reps;
        int grams;
        if (request.Reps is null && request.WeightKg is null)
        {
            if (item.Sets.OrderBy(s => s.SetNumber).LastOrDefault() is not { } previous)
            {
                return TrainingErrors.NothingToCopy;
            }

            (reps, grams) = (previous.Reps, previous.WeightGrams);
        }
        else
        {
            (reps, grams) = (request.Reps ?? 0, Grams(request.WeightKg ?? 0));
        }

        db.Sets.Add(item.AddSet(reps, grams, who.ActorUserId));
        await JoinAsync(workout, who, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return (await FindAsync(who.OwnerUserId, workout.Id, cancellationToken))!;
    }

    public async Task<Result<Workout>> ChangeSetAsync(Logger who, Guid setId, SetRequest request, CancellationToken cancellationToken)
    {
        if (await SetAsync(who, setId, cancellationToken) is not { } found)
        {
            return TrainingErrors.SetNotFound;
        }

        if (!who.CanEdit(found.Set))
        {
            return TrainingErrors.NotYourEntry;
        }

        found.Set.Change(request.Reps ?? found.Set.Reps, request.WeightKg is { } kg ? Grams(kg) : found.Set.WeightGrams);
        await db.SaveChangesAsync(cancellationToken);
        return (await FindAsync(who.OwnerUserId, found.Workout.Id, cancellationToken))!;
    }

    public async Task<Result<Workout>> DeleteSetAsync(Logger who, Guid setId, CancellationToken cancellationToken)
    {
        if (await SetAsync(who, setId, cancellationToken) is not { } found)
        {
            return TrainingErrors.SetNotFound;
        }

        if (!who.CanEdit(found.Set))
        {
            return TrainingErrors.NotYourEntry;
        }

        found.Item.RemoveSet(found.Set);
        db.Sets.Remove(found.Set);
        await db.SaveChangesAsync(cancellationToken);
        return (await FindAsync(who.OwnerUserId, found.Workout.Id, cancellationToken))!;
    }

    public async Task<Result<Workout>> FinishAsync(Logger who, Guid workoutId, CancellationToken cancellationToken)
    {
        if (await FindAsync(who.OwnerUserId, workoutId, cancellationToken) is not { } workout)
        {
            return TrainingErrors.WorkoutNotFound;
        }

        workout.Finish(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return workout;
    }

    public async Task<Result<ProgressResponse>> ProgressAsync(Guid userId, Guid exerciseId, CancellationToken cancellationToken)
    {
        if (await db.Exercises.AsNoTracking().FirstOrDefaultAsync(e => e.Id == exerciseId && e.UserId == userId, cancellationToken) is not { } exercise)
        {
            return TrainingErrors.ExerciseNotFound;
        }

        var rows = await (
            from item in db.WorkoutExercises.AsNoTracking()
            join w in db.Workouts.AsNoTracking() on item.WorkoutId equals w.Id
            where w.UserId == userId && item.ExerciseId == exerciseId
            from s in db.Sets.AsNoTracking().Where(s => s.WorkoutExerciseId == item.Id)
            select new { w.Date, s.Reps, s.WeightGrams }).ToListAsync(cancellationToken);

        var points = rows.GroupBy(r => r.Date).OrderBy(g => g.Key)
            .Select(g => PersonalRecords.Day(g.Key, [.. g.Select(r => (r.Reps, r.WeightGrams))]))
            .ToList();
        return new ProgressResponse(
            exercise.Id, exercise.Name,
            points.Count == 0 ? null : points.Max(p => p.HeaviestKg),
            points.Count == 0 ? null : points.Max(p => p.EstimatedOneRepMaxKg),
            points);
    }

    /// <summary>The response: names of who entered each set, edit rights for the caller, and last time's sets.</summary>
    public async Task<WorkoutResponse> ResponseAsync(Workout workout, Logger who, CancellationToken cancellationToken)
    {
        var exerciseIds = workout.Exercises.Select(e => e.ExerciseId).ToList();
        var names = await db.Exercises.AsNoTracking().Where(e => exerciseIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Name, cancellationToken);
        var loggers = workout.Exercises.SelectMany(e => e.Sets).Select(s => s.LoggedByUserId).Distinct().ToList();
        var people = loggers.Count == 0
            ? new Dictionary<Guid, string>()
            : (await identity.GetContactsAsync(loggers, cancellationToken)).ToDictionary(c => c.UserId, c => $"{c.FirstName} {c.LastName}".Trim());

        var items = new List<WorkoutExerciseResponse>();
        foreach (var item in workout.Exercises.OrderBy(e => e.Order))
        {
            var (lastDate, lastSets) = await LastTimeAsync(workout, item.ExerciseId, cancellationToken);
            items.Add(new WorkoutExerciseResponse(
                item.Id, item.ExerciseId, names.GetValueOrDefault(item.ExerciseId, ""), item.Order,
                [.. item.Sets.OrderBy(s => s.SetNumber).Select(s => new SetResponse(
                    s.Id, s.SetNumber, s.Reps, Kg(s.WeightGrams), s.LoggedByUserId, people.GetValueOrDefault(s.LoggedByUserId, ""), who.CanEdit(s)))],
                lastDate, lastSets));
        }

        return new WorkoutResponse(
            workout.Id, workout.UserId, workout.TenantGymId, workout.Date, workout.TrainingMode.ToString(), workout.TrainerGymUserId,
            workout.StartedAt, workout.FinishedAt, workout.Notes, items);
    }

    public static int Grams(decimal kg) => (int)Math.Round(kg * 1000m, MidpointRounding.AwayFromZero);

    public static decimal Kg(int grams) => grams / 1000m;

    private IQueryable<Workout> Full() => db.Workouts.Include(w => w.Exercises).ThenInclude(e => e.Sets).AsSplitQuery();

    /// <summary>Members write in any of their workouts (fixing mistakes later too); trainers only in the open one.</summary>
    private async Task<Workout?> WritableAsync(Logger who, Guid workoutId, CancellationToken cancellationToken) =>
        await FindAsync(who.OwnerUserId, workoutId, cancellationToken) is { } workout && (!who.IsTrainer || workout.IsOpen) ? workout : null;

    private async Task<(WorkoutSet Set, WorkoutExercise Item, Workout Workout)?> SetAsync(Logger who, Guid setId, CancellationToken cancellationToken)
    {
        var set = await db.Sets.FirstOrDefaultAsync(s => s.Id == setId, cancellationToken);
        var item = set is null ? null : await db.WorkoutExercises.Include(e => e.Sets).FirstAsync(e => e.Id == set.WorkoutExerciseId, cancellationToken);
        var workout = item is null ? null : await WritableAsync(who, item.WorkoutId, cancellationToken);
        if (set is null || item is null || workout is null)
        {
            return null;
        }

        // The same tracked instances as in the loaded workout, so renumbering and removing stay consistent.
        var tracked = workout.Exercises.Single(e => e.Id == item.Id);
        return (tracked.Sets.Single(s => s.Id == setId), tracked, workout);
    }

    private async Task<(DateOnly? Date, List<LastTimeSet> Sets)> LastTimeAsync(Workout current, Guid exerciseId, CancellationToken cancellationToken)
    {
        var previous = await (
                from item in db.WorkoutExercises.AsNoTracking()
                join w in db.Workouts.AsNoTracking() on item.WorkoutId equals w.Id
                where w.UserId == current.UserId && w.Id != current.Id && item.ExerciseId == exerciseId && w.StartedAt < current.StartedAt
                orderby w.StartedAt descending
                select new { item.Id, w.Date })
            .FirstOrDefaultAsync(cancellationToken);
        if (previous is null)
        {
            return (null, []);
        }

        var sets = await db.Sets.AsNoTracking().Where(s => s.WorkoutExerciseId == previous.Id).OrderBy(s => s.SetNumber).ToListAsync(cancellationToken);
        return (previous.Date, [.. sets.Select(s => new LastTimeSet(s.Reps, Kg(s.WeightGrams)))]);
    }
}

/// <summary>Personal records are calculated from the sets, never stored (#183), so editing a set can't leave a stale record.</summary>
internal static class PersonalRecords
{
    /// <summary>Epley's estimate of the one-rep max: weight × (1 + reps / 30); a single rep is the weight itself.</summary>
    public static decimal EstimatedOneRepMaxKg(int reps, int weightGrams) =>
        reps <= 0 ? 0 : reps == 1 ? Logbook.Kg(weightGrams) : Math.Round(Logbook.Kg(weightGrams) * (1 + reps / 30m), 1);

    public static ProgressPoint Day(DateOnly date, IReadOnlyList<(int Reps, int WeightGrams)> sets)
    {
        var done = sets.Where(s => s.Reps > 0).ToList();
        return new ProgressPoint(
            date,
            done.Count == 0 ? 0 : Logbook.Kg(done.Max(s => s.WeightGrams)),
            done.Count == 0 ? 0 : done.Max(s => EstimatedOneRepMaxKg(s.Reps, s.WeightGrams)),
            Logbook.Kg(done.Sum(s => s.Reps * s.WeightGrams)));
    }
}
