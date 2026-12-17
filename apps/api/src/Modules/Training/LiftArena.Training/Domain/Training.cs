using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Training.Domain;

/// <summary>Solo: the member alone. SemiPersonal / Personal: with their assigned trainer (CLAUDE.md, training modes).</summary>
internal enum TrainingMode
{
    Solo,
    SemiPersonal,
    Personal,
}

/// <summary>
/// An exercise in a person's own list (#183, flow 10). No preset library: people name exercises themselves ("Dips machine
/// (triceps)"), and the list follows them to other gyms. Unique per person, ignoring case. Renaming keeps the history;
/// archiving hides it from the picker without touching old logs.
/// </summary>
internal sealed class Exercise : Entity, INotTenantScoped
{
    public const int MaxNameLength = 100;

    private Exercise(Guid userId, string name, string nameKey, Guid createdByUserId)
    {
        UserId = userId;
        Name = name;
        NameKey = nameKey;
        CreatedByUserId = createdByUserId;
    }

    public Guid UserId { get; private set; }

    public string Name { get; private set; }

    /// <summary>The name in lower case without extra spaces: the unique key, so "Bench press" and "bench  press" are one.</summary>
    public string NameKey { get; private set; }

    /// <summary>The member, or the trainer who created it while logging for them (it still goes into the member's list).</summary>
    public Guid CreatedByUserId { get; private set; }

    public DateTimeOffset? ArchivedAt { get; private set; }

    public static Exercise Create(Guid userId, string name, Guid createdByUserId)
    {
        var clean = Clean(name);
        return new Exercise(userId, clean, KeyOf(clean), createdByUserId);
    }

    public void Rename(string name)
    {
        Name = Clean(name);
        NameKey = KeyOf(Name);
    }

    public void Archive(DateTimeOffset now) => ArchivedAt ??= now;

    public void Restore() => ArchivedAt = null;

    public static string Clean(string name) => string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    public static string KeyOf(string name) => Clean(name).ToLowerInvariant();
}

/// <summary>
/// One training session of a person (#183). It belongs to the person, not the gym: they always see it, even after leaving.
/// One open workout per person at a time (a partial unique index), shared by the member and their trainer: whoever starts
/// first opens it, the other joins it. Open workouts are finished at the end of the gym's day.
/// </summary>
internal sealed class Workout : Entity, INotTenantScoped
{
    private readonly List<WorkoutExercise> _exercises = [];

    private Workout(Guid userId, Guid tenantGymId, DateOnly date, Guid loggedByUserId)
    {
        UserId = userId;
        TenantGymId = tenantGymId;
        Date = date;
        LoggedByUserId = loggedByUserId;
    }

    public Guid UserId { get; private set; }

    /// <summary>
    /// The gym it was done at. Not called gym_id on purpose: that name marks gym-owned tables with row-level security, and
    /// a workout is the person's.
    /// </summary>
    public Guid TenantGymId { get; private set; }

    public TrainingMode TrainingMode { get; private set; } = TrainingMode.Solo;

    public Guid? TrainerGymUserId { get; private set; }

    /// <summary>Who started it (the member or their trainer).</summary>
    public Guid LoggedByUserId { get; private set; }

    /// <summary>The day in the gym's time zone.</summary>
    public DateOnly Date { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset? FinishedAt { get; private set; }

    public string? Notes { get; private set; }

    public IReadOnlyList<WorkoutExercise> Exercises => _exercises;

    public bool IsOpen => FinishedAt is null;

    public static Workout Start(Guid userId, Guid gymId, DateOnly date, Guid startedByUserId, DateTimeOffset now) =>
        new(userId, gymId, date, startedByUserId) { StartedAt = now };

    /// <summary>A trainer logging marks the workout as trained with them (the mode of their assignment).</summary>
    public void WithTrainer(Guid trainerGymUserId, TrainingMode mode)
    {
        TrainerGymUserId = trainerGymUserId;
        TrainingMode = mode;
    }

    public void Finish(DateTimeOffset at) => FinishedAt ??= at;

    public void ChangeNotes(string? notes) => Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();

    public WorkoutExercise Add(Guid exerciseId, Guid addedByUserId)
    {
        var item = new WorkoutExercise(Id, exerciseId, _exercises.Count == 0 ? 1 : _exercises.Max(e => e.Order) + 1, addedByUserId);
        _exercises.Add(item);
        return item;
    }

    public void Remove(WorkoutExercise item) => _exercises.Remove(item);
}

internal sealed class WorkoutExercise : Entity, INotTenantScoped
{
    private readonly List<WorkoutSet> _sets = [];

    internal WorkoutExercise(Guid workoutId, Guid exerciseId, int order, Guid addedByUserId)
    {
        WorkoutId = workoutId;
        ExerciseId = exerciseId;
        Order = order;
        AddedByUserId = addedByUserId;
    }

    public Guid WorkoutId { get; private set; }

    public Guid ExerciseId { get; private set; }

    public int Order { get; private set; }

    public Guid AddedByUserId { get; private set; }

    public string? Notes { get; private set; }

    public IReadOnlyList<WorkoutSet> Sets => _sets;

    public WorkoutSet AddSet(int reps, int weightGrams, Guid loggedByUserId)
    {
        var set = new WorkoutSet(Id, _sets.Count + 1, reps, weightGrams, loggedByUserId);
        _sets.Add(set);
        return set;
    }

    /// <summary>Removes a set and numbers the rest 1, 2, 3 again.</summary>
    public void RemoveSet(WorkoutSet set)
    {
        _sets.Remove(set);
        var number = 1;
        foreach (var s in _sets.OrderBy(s => s.SetNumber))
        {
            s.Renumber(number++);
        }
    }
}

/// <summary>One set: reps × weight. One row per set because the weight often changes between sets. Keeps who entered it.</summary>
internal sealed class WorkoutSet : Entity, INotTenantScoped
{
    internal WorkoutSet(Guid workoutExerciseId, int setNumber, int reps, int weightGrams, Guid loggedByUserId)
    {
        WorkoutExerciseId = workoutExerciseId;
        SetNumber = setNumber;
        Reps = reps;
        WeightGrams = weightGrams;
        LoggedByUserId = loggedByUserId;
    }

    public Guid WorkoutExerciseId { get; private set; }

    public int SetNumber { get; private set; }

    public int Reps { get; private set; }

    /// <summary>Weight in grams (whole numbers, like money in minor units: no floating point in the database).</summary>
    public int WeightGrams { get; private set; }

    public Guid LoggedByUserId { get; private set; }

    public void Change(int reps, int weightGrams)
    {
        Reps = reps;
        WeightGrams = weightGrams;
    }

    internal void Renumber(int setNumber) => SetNumber = setNumber;
}

/// <summary>Body weight (and optionally body fat) on a day, for the trend chart.</summary>
internal sealed class BodyMeasurement : Entity, INotTenantScoped
{
    private BodyMeasurement(Guid userId, DateOnly date, int weightGrams, int? bodyFatPerMille, string? notes)
    {
        UserId = userId;
        Date = date;
        WeightGrams = weightGrams;
        BodyFatPerMille = bodyFatPerMille;
        Notes = notes;
    }

    public Guid UserId { get; private set; }

    public DateOnly Date { get; private set; }

    public int WeightGrams { get; private set; }

    /// <summary>Body fat in tenths of a percent (18.5 % = 185), whole numbers like the weight.</summary>
    public int? BodyFatPerMille { get; private set; }

    public string? Notes { get; private set; }

    public static BodyMeasurement Record(Guid userId, DateOnly date, int weightGrams, int? bodyFatPerMille, string? notes) =>
        new(userId, date, weightGrams, bodyFatPerMille, string.IsNullOrWhiteSpace(notes) ? null : notes.Trim());
}

internal static class TrainingErrors
{
    public static readonly Error ExerciseNotFound = Error.NotFound("training.exercise_not_found", "No such exercise in this list.");

    public static readonly Error ExerciseNameTaken = Error.Conflict("training.exercise_name_taken", "This list already has an exercise with that name.");

    public static readonly Error ExerciseArchived = Error.Conflict("training.exercise_archived", "This exercise is archived; restore it first.");

    public static readonly Error WorkoutNotFound = Error.NotFound("training.workout_not_found", "No such workout.");

    public static readonly Error SetNotFound = Error.NotFound("training.set_not_found", "No such set.");

    /// <summary>A trainer may change only the sets they entered themselves.</summary>
    public static readonly Error NotYourEntry = Error.Forbidden("training.not_your_entry", "Only the person who entered this can change it.");

    /// <summary>Starting a workout at a gym the person doesn't belong to.</summary>
    public static readonly Error NotAtThisGym = Error.NotFound("training.not_at_this_gym", "You aren't a member of this gym.");

    /// <summary>A trainer asking about someone who isn't (or is no longer) their member.</summary>
    public static readonly Error MemberNotAssigned = Error.NotFound("training.member_not_assigned", "This person isn't one of your members.");

    /// <summary>"+ Add set" without values needs an earlier set to copy.</summary>
    public static readonly Error NothingToCopy = Error.Validation("training.nothing_to_copy", "Enter reps and weight for the first set.");

    public static readonly Error MeasurementNotFound = Error.NotFound("training.measurement_not_found", "No such measurement.");
}
