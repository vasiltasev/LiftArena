using FluentValidation;
using LiftArena.Billing.Contracts;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using LiftArena.Training.Domain;
using LiftArena.Training.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Training.Features;

internal sealed record StartWorkoutRequest(Guid GymId);

internal sealed record WorkoutNotesRequest(string? Notes);

/// <param name="BodyFatPercent">Optional, one decimal (18.5).</param>
internal sealed record BodyMeasurementRequest(DateOnly Date, decimal WeightKg, decimal? BodyFatPercent, string? Notes);

internal sealed record BodyMeasurementResponse(Guid Id, DateOnly Date, decimal WeightKg, decimal? BodyFatPercent, string? Notes);

internal sealed class CreateExerciseValidator : AbstractValidator<CreateExerciseRequest>
{
    public CreateExerciseValidator() =>
        RuleFor(r => r.Name).Must(n => !string.IsNullOrWhiteSpace(n)).WithErrorCode("common.required")
            .MaximumLength(Exercise.MaxNameLength).WithErrorCode("common.too_long");
}

internal sealed class SetValidator : AbstractValidator<SetRequest>
{
    public SetValidator()
    {
        RuleFor(r => r.Reps).InclusiveBetween(1, Logbook.MaxReps).When(r => r.Reps is not null).WithErrorCode("training.reps_invalid");
        RuleFor(r => r.WeightKg).Must(w => w is >= 0 and <= Logbook.MaxWeightKg && decimal.Round(w.Value, 3) == w)
            .When(r => r.WeightKg is not null).WithErrorCode("training.weight_invalid");
    }
}

internal sealed class BodyMeasurementValidator : AbstractValidator<BodyMeasurementRequest>
{
    public BodyMeasurementValidator()
    {
        RuleFor(r => r.WeightKg).InclusiveBetween(20, 400).WithErrorCode("training.weight_invalid");
        RuleFor(r => r.BodyFatPercent).InclusiveBetween(1, 75).When(r => r.BodyFatPercent is not null).WithErrorCode("training.body_fat_invalid");
        RuleFor(r => r.Notes).MaximumLength(500).WithErrorCode("common.too_long");
    }
}

/// <summary>
/// Workout logging (#183, flow 10). A person's own logbook under <c>/me</c> (it follows them across gyms), and the same
/// logbook for their trainer under <c>/gyms/{gymId}/members/{gymUserId}</c> while the member is assigned to them.
/// </summary>
internal static class TrainingEndpoints
{
    public static void MapMine(RouteGroupBuilder me)
    {
        var mine = me.MapGroup("").WithTags("Training").RequireAuthorization();
        mine.MapGet("/exercises", MyExercisesAsync).WithName("GetMyExercises").WithSummary("My exercise list (search by name)");
        mine.MapPost("/exercises", CreateMyExerciseAsync).WithName("CreateMyExercise").WithSummary("Add an exercise to my list")
            .WithValidation<CreateExerciseRequest>().ProducesProblem(StatusCodes.Status409Conflict);
        mine.MapPatch("/exercises/{id:guid}", RenameAsync).WithName("RenameMyExercise").WithSummary("Rename an exercise (history kept)")
            .WithValidation<CreateExerciseRequest>().ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        mine.MapPost("/exercises/{id:guid}/archive", (Guid id, ICurrentUser user, TrainingDbContext db, TimeProvider clock, CancellationToken ct) => ArchiveAsync(id, true, user, db, clock, ct))
            .WithName("ArchiveMyExercise").WithSummary("Hide an exercise from the picker (logs kept)").ProducesProblem(StatusCodes.Status404NotFound);
        mine.MapPost("/exercises/{id:guid}/restore", (Guid id, ICurrentUser user, TrainingDbContext db, TimeProvider clock, CancellationToken ct) => ArchiveAsync(id, false, user, db, clock, ct))
            .WithName("RestoreMyExercise").WithSummary("Show an archived exercise again").ProducesProblem(StatusCodes.Status404NotFound);
        mine.MapGet("/exercises/{id:guid}/progress", MyProgressAsync).WithName("GetMyExerciseProgress")
            .WithSummary("Personal records and the chart of one exercise").ProducesProblem(StatusCodes.Status404NotFound);

        mine.MapGet("/workouts", MyHistoryAsync).WithName("GetMyWorkouts").WithSummary("My workouts, newest first (cursor)");
        mine.MapGet("/workouts/days", MyDaysAsync).WithName("GetMyWorkoutDays").WithSummary("Days with a workout between two dates (max 62 days), for the calendar")
            .ProducesValidationProblem();
        mine.MapGet("/workouts/open", MyOpenAsync).WithName("GetMyOpenWorkout").WithSummary("My open workout (204 when there is none)");
        mine.MapPost("/workouts", StartMineAsync).WithName("StartMyWorkout").WithSummary("Start a workout at a gym, or get the open one")
            .ProducesProblem(StatusCodes.Status404NotFound);
        mine.MapGet("/workouts/{id:guid}", MyWorkoutAsync).WithName("GetMyWorkout").WithSummary("One of my workouts").ProducesProblem(StatusCodes.Status404NotFound);
        mine.MapPatch("/workouts/{id:guid}", NotesAsync).WithName("UpdateMyWorkout").WithSummary("Notes on a workout").ProducesProblem(StatusCodes.Status404NotFound);
        mine.MapDelete("/workouts/{id:guid}", DeleteWorkoutAsync).WithName("DeleteMyWorkout").WithSummary("Delete one of my workouts")
            .ProducesProblem(StatusCodes.Status404NotFound);
        mine.MapPost("/workouts/{id:guid}/finish", (Guid id, ICurrentUser user, Logbook book, CancellationToken ct) => Respond(Me(user), book, book.FinishAsync(Me(user), id, ct), ct))
            .WithName("FinishMyWorkout").WithSummary("Finish a workout").ProducesProblem(StatusCodes.Status404NotFound);
        mine.MapPost("/workouts/{id:guid}/exercises", (Guid id, AddWorkoutExerciseRequest request, ICurrentUser user, Logbook book, CancellationToken ct) =>
                Respond(Me(user), book, book.AddExerciseAsync(Me(user), id, request.ExerciseId, ct), ct))
            .WithName("AddMyWorkoutExercise").WithSummary("Add an exercise from my list to a workout").ProducesProblem(StatusCodes.Status404NotFound);
        mine.MapPost("/workout-exercises/{id:guid}/sets", (Guid id, SetRequest request, ICurrentUser user, Logbook book, CancellationToken ct) =>
                Respond(Me(user), book, book.AddSetAsync(Me(user), id, request, ct), ct))
            .WithName("AddMySet").WithSummary("Add a set (empty body copies the previous set)").WithValidation<SetRequest>().ProducesProblem(StatusCodes.Status404NotFound);
        mine.MapPatch("/sets/{id:guid}", (Guid id, SetRequest request, ICurrentUser user, Logbook book, CancellationToken ct) =>
                Respond(Me(user), book, book.ChangeSetAsync(Me(user), id, request, ct), ct))
            .WithName("UpdateMySet").WithSummary("Change a set").WithValidation<SetRequest>().ProducesProblem(StatusCodes.Status404NotFound);
        mine.MapDelete("/sets/{id:guid}", (Guid id, ICurrentUser user, Logbook book, CancellationToken ct) => Respond(Me(user), book, book.DeleteSetAsync(Me(user), id, ct), ct))
            .WithName("DeleteMySet").WithSummary("Delete a set").ProducesProblem(StatusCodes.Status404NotFound);

        mine.MapGet("/body-measurements", MeasurementsAsync).WithName("GetMyBodyMeasurements").WithSummary("My body weight log, newest first");
        mine.MapPost("/body-measurements", AddMeasurementAsync).WithName("AddMyBodyMeasurement").WithSummary("Record my body weight")
            .WithValidation<BodyMeasurementRequest>();
        mine.MapDelete("/body-measurements/{id:guid}", DeleteMeasurementAsync).WithName("DeleteMyBodyMeasurement").WithSummary("Delete a body weight entry")
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    public static void MapTrainer(RouteGroupBuilder gym)
    {
        var member = gym.MapGroup("/members/{gymUserId:guid}").WithTags("Training");
        member.MapGet("/exercises", async (Guid gymUserId, string? search, Trainer trainer, Logbook book, CancellationToken ct) =>
                await trainer.ForAsync(gymUserId, ct) is { } who ? (IResult)TypedResults.Ok(await book.ExercisesAsync(who.OwnerUserId, search, false, ct)) : NotAssigned())
            .RequirePermission(Permissions.WorkoutsLog).WithName("GetMemberExercises").WithSummary("My member's exercise list (assigned trainer)").Produces<List<ExerciseResponse>>();
        member.MapPost("/exercises", async (Guid gymUserId, CreateExerciseRequest request, Trainer trainer, Logbook book, CancellationToken ct) =>
                await trainer.ForAsync(gymUserId, ct) is { } who ? Created(await book.CreateExerciseAsync(who, request.Name, ct)) : NotAssigned())
            .RequirePermission(Permissions.WorkoutsLog).WithName("CreateMemberExercise").WithSummary("Add an exercise to my member's list").WithValidation<CreateExerciseRequest>()
            .Produces<ExerciseResponse>(StatusCodes.Status201Created).ProducesProblem(StatusCodes.Status409Conflict);
        member.MapGet("/exercises/{exerciseId:guid}/progress", async (Guid gymUserId, Guid exerciseId, Trainer trainer, Logbook book, CancellationToken ct) =>
                await trainer.ForAsync(gymUserId, ct) is { } who ? Ok(await book.ProgressAsync(who.OwnerUserId, exerciseId, ct)) : NotAssigned())
            .RequirePermission(Permissions.WorkoutsLog).WithName("GetMemberExerciseProgress").WithSummary("My member's records and chart of one exercise").Produces<ProgressResponse>();
        member.MapGet("/workouts", async (Guid gymUserId, Guid? cursor, int? limit, Trainer trainer, Logbook book, CancellationToken ct) =>
                await trainer.ForAsync(gymUserId, ct) is { } who ? (IResult)TypedResults.Ok(await book.HistoryAsync(who.OwnerUserId, cursor, limit, ct)) : NotAssigned())
            .RequirePermission(Permissions.WorkoutsLog).WithName("GetMemberWorkouts").WithSummary("My member's workouts, all of them (cursor)").Produces<WorkoutPage>();
        member.MapGet("/workouts/open", async (Guid gymUserId, Trainer trainer, Logbook book, CancellationToken ct) =>
                await trainer.ForAsync(gymUserId, ct) is not { } who ? NotAssigned()
                : await book.OpenAsync(who.OwnerUserId, ct) is { } open ? TypedResults.Ok(await book.ResponseAsync(open, who, ct)) : TypedResults.NoContent())
            .RequirePermission(Permissions.WorkoutsLog).WithName("GetMemberOpenWorkout").WithSummary("My member's open workout (204 when there is none)").Produces<WorkoutResponse>().Produces(StatusCodes.Status204NoContent);
        member.MapPost("/workouts", async (Guid gymUserId, Trainer trainer, ITenantContext tenant, ITenancyApi tenancy, Logbook book, CancellationToken ct) =>
            {
                if (await trainer.ForAsync(gymUserId, ct) is not { } who)
                {
                    return NotAssigned();
                }

                var gym = (await tenancy.GetGymByIdAsync(tenant.GymId!.Value, ct))!;
                var (workout, created) = await book.StartAsync(who, gym.Id, gym.DefaultTimeZone, ct);
                var body = await book.ResponseAsync(workout, who, ct);
                return created ? TypedResults.Created($"/api/v1/gyms/{gym.Id}/members/{gymUserId}/workouts/{workout.Id}", body) : TypedResults.Ok(body);
            })
            .RequirePermission(Permissions.WorkoutsLog).WithName("StartMemberWorkout").WithSummary("Start my member's workout, or join the open one").Produces<WorkoutResponse>().Produces<WorkoutResponse>(StatusCodes.Status201Created);
        member.MapGet("/workouts/{workoutId:guid}", async (Guid gymUserId, Guid workoutId, Trainer trainer, Logbook book, CancellationToken ct) =>
                await trainer.ForAsync(gymUserId, ct) is not { } who ? NotAssigned()
                : await book.FindAsync(who.OwnerUserId, workoutId, ct) is { } workout ? TypedResults.Ok(await book.ResponseAsync(workout, who, ct)) : TrainingErrors.WorkoutNotFound.ToProblem())
            .RequirePermission(Permissions.WorkoutsLog).WithName("GetMemberWorkout").WithSummary("One of my member's workouts").Produces<WorkoutResponse>();
        member.MapPost("/workouts/{workoutId:guid}/finish", async (Guid gymUserId, Guid workoutId, Trainer trainer, Logbook book, CancellationToken ct) =>
                await trainer.ForAsync(gymUserId, ct) is { } who ? await RespondAsync(who, book, book.FinishAsync(who, workoutId, ct), ct) : NotAssigned())
            .RequirePermission(Permissions.WorkoutsLog).WithName("FinishMemberWorkout").WithSummary("Finish my member's workout").Produces<WorkoutResponse>();
        member.MapPost("/workouts/{workoutId:guid}/exercises", async (Guid gymUserId, Guid workoutId, AddWorkoutExerciseRequest request, Trainer trainer, Logbook book, CancellationToken ct) =>
                await trainer.ForAsync(gymUserId, ct) is { } who ? await RespondAsync(who, book, book.AddExerciseAsync(who, workoutId, request.ExerciseId, ct), ct) : NotAssigned())
            .RequirePermission(Permissions.WorkoutsLog).WithName("AddMemberWorkoutExercise").WithSummary("Add an exercise to my member's open workout").Produces<WorkoutResponse>();
        member.MapPost("/workout-exercises/{id:guid}/sets", async (Guid gymUserId, Guid id, SetRequest request, Trainer trainer, Logbook book, CancellationToken ct) =>
                await trainer.ForAsync(gymUserId, ct) is { } who ? await RespondAsync(who, book, book.AddSetAsync(who, id, request, ct), ct) : NotAssigned())
            .RequirePermission(Permissions.WorkoutsLog).WithName("AddMemberSet").WithSummary("Add a set to my member's open workout").WithValidation<SetRequest>().Produces<WorkoutResponse>();
        member.MapPatch("/sets/{id:guid}", async (Guid gymUserId, Guid id, SetRequest request, Trainer trainer, Logbook book, CancellationToken ct) =>
                await trainer.ForAsync(gymUserId, ct) is { } who ? await RespondAsync(who, book, book.ChangeSetAsync(who, id, request, ct), ct) : NotAssigned())
            .RequirePermission(Permissions.WorkoutsLog).WithName("UpdateMemberSet").WithSummary("Change a set I entered for my member").WithValidation<SetRequest>().Produces<WorkoutResponse>();
        member.MapDelete("/sets/{id:guid}", async (Guid gymUserId, Guid id, Trainer trainer, Logbook book, CancellationToken ct) =>
                await trainer.ForAsync(gymUserId, ct) is { } who ? await RespondAsync(who, book, book.DeleteSetAsync(who, id, ct), ct) : NotAssigned())
            .RequirePermission(Permissions.WorkoutsLog).WithName("DeleteMemberSet").WithSummary("Delete a set I entered for my member").Produces<WorkoutResponse>();
    }

    private static Logger Me(ICurrentUser user)
    {
        var id = user.UserId ?? throw new InvalidOperationException("Signed-in endpoint without a user.");
        return new Logger(id, id);
    }

    private static async Task<Results<Ok<WorkoutResponse>, ProblemHttpResult>> Respond(Logger who, Logbook book, Task<Result<Workout>> work, CancellationToken ct)
    {
        var result = await work;
        return result.IsSuccess ? TypedResults.Ok(await book.ResponseAsync(result.Value, who, ct)) : result.Error!.ToProblem();
    }

    private static async Task<IResult> RespondAsync(Logger who, Logbook book, Task<Result<Workout>> work, CancellationToken ct) =>
        await Respond(who, book, work, ct);

    private static IResult NotAssigned() => TrainingErrors.MemberNotAssigned.ToProblem();

    private static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error!.ToProblem();

    private static IResult Created(Result<Exercise> result) =>
        result.IsSuccess
            ? TypedResults.Created((string?)null, new ExerciseResponse(result.Value.Id, result.Value.Name, false))
            : result.Error!.ToProblem();

    private static async Task<Ok<List<ExerciseResponse>>> MyExercisesAsync(
        string? search, bool? includeArchived, ICurrentUser user, Logbook book, CancellationToken cancellationToken) =>
        TypedResults.Ok(await book.ExercisesAsync(Me(user).OwnerUserId, search, includeArchived ?? false, cancellationToken));

    private static async Task<Results<Created<ExerciseResponse>, ProblemHttpResult>> CreateMyExerciseAsync(
        CreateExerciseRequest request, ICurrentUser user, Logbook book, CancellationToken cancellationToken)
    {
        var result = await book.CreateExerciseAsync(Me(user), request.Name, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"/api/v1/me/exercises/{result.Value.Id}", new ExerciseResponse(result.Value.Id, result.Value.Name, false))
            : result.Error!.ToProblem();
    }

    private static async Task<Results<Ok<ExerciseResponse>, ProblemHttpResult>> RenameAsync(
        Guid id, CreateExerciseRequest request, ICurrentUser user, TrainingDbContext db, CancellationToken cancellationToken)
    {
        var me = Me(user).OwnerUserId;
        if (await db.Exercises.FirstOrDefaultAsync(e => e.Id == id && e.UserId == me, cancellationToken) is not { } exercise)
        {
            return TrainingErrors.ExerciseNotFound.ToProblem();
        }

        var key = Exercise.KeyOf(request.Name);
        if (await db.Exercises.AnyAsync(e => e.UserId == me && e.NameKey == key && e.Id != id, cancellationToken))
        {
            return TrainingErrors.ExerciseNameTaken.ToProblem();
        }

        exercise.Rename(request.Name);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(new ExerciseResponse(exercise.Id, exercise.Name, exercise.ArchivedAt is not null));
    }

    private static async Task<Results<Ok<ExerciseResponse>, ProblemHttpResult>> ArchiveAsync(
        Guid id, bool archive, ICurrentUser user, TrainingDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var me = Me(user).OwnerUserId;
        if (await db.Exercises.FirstOrDefaultAsync(e => e.Id == id && e.UserId == me, cancellationToken) is not { } exercise)
        {
            return TrainingErrors.ExerciseNotFound.ToProblem();
        }

        if (archive)
        {
            exercise.Archive(clock.GetUtcNow());
        }
        else
        {
            exercise.Restore();
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(new ExerciseResponse(exercise.Id, exercise.Name, exercise.ArchivedAt is not null));
    }

    private static async Task<Results<Ok<ProgressResponse>, ProblemHttpResult>> MyProgressAsync(
        Guid id, ICurrentUser user, Logbook book, CancellationToken cancellationToken)
    {
        var result = await book.ProgressAsync(Me(user).OwnerUserId, id, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error!.ToProblem();
    }

    private static async Task<Ok<WorkoutPage>> MyHistoryAsync(Guid? cursor, int? limit, ICurrentUser user, Logbook book, CancellationToken cancellationToken) =>
        TypedResults.Ok(await book.HistoryAsync(Me(user).OwnerUserId, cursor, limit, cancellationToken));

    private static async Task<Results<Ok<List<WorkoutDay>>, ProblemHttpResult>> MyDaysAsync(
        DateOnly from, DateOnly to, ICurrentUser user, Logbook book, CancellationToken cancellationToken) =>
        to < from || to.DayNumber - from.DayNumber > 61
            ? ValidationProblems.Field("to", "training.range_invalid")
            : TypedResults.Ok(await book.DaysAsync(Me(user).OwnerUserId, from, to, cancellationToken));

    private static async Task<Results<Ok<WorkoutResponse>, NoContent>> MyOpenAsync(ICurrentUser user, Logbook book, CancellationToken cancellationToken)
    {
        var me = Me(user);
        return await book.OpenAsync(me.OwnerUserId, cancellationToken) is { } open
            ? TypedResults.Ok(await book.ResponseAsync(open, me, cancellationToken))
            : TypedResults.NoContent();
    }

    private static async Task<Results<Created<WorkoutResponse>, Ok<WorkoutResponse>, ProblemHttpResult>> StartMineAsync(
        StartWorkoutRequest request, ICurrentUser user, ITenancyApi tenancy, Logbook book, CancellationToken cancellationToken)
    {
        var me = Me(user);
        var person = await tenancy.FindGymUserAsync(request.GymId, me.OwnerUserId, cancellationToken);
        if (person is not { Status: "Active" } || await tenancy.GetGymByIdAsync(request.GymId, cancellationToken) is not { } gym)
        {
            return TrainingErrors.NotAtThisGym.ToProblem();
        }

        var (workout, created) = await book.StartAsync(me, gym.Id, gym.DefaultTimeZone, cancellationToken);
        var body = await book.ResponseAsync(workout, me, cancellationToken);
        return created ? TypedResults.Created($"/api/v1/me/workouts/{workout.Id}", body) : TypedResults.Ok(body);
    }

    private static async Task<Results<Ok<WorkoutResponse>, ProblemHttpResult>> MyWorkoutAsync(Guid id, ICurrentUser user, Logbook book, CancellationToken cancellationToken)
    {
        var me = Me(user);
        return await book.FindAsync(me.OwnerUserId, id, cancellationToken) is { } workout
            ? TypedResults.Ok(await book.ResponseAsync(workout, me, cancellationToken))
            : TrainingErrors.WorkoutNotFound.ToProblem();
    }

    private static async Task<Results<Ok<WorkoutResponse>, ProblemHttpResult>> NotesAsync(
        Guid id, WorkoutNotesRequest request, ICurrentUser user, Logbook book, TrainingDbContext db, CancellationToken cancellationToken)
    {
        var me = Me(user);
        if (await book.FindAsync(me.OwnerUserId, id, cancellationToken) is not { } workout)
        {
            return TrainingErrors.WorkoutNotFound.ToProblem();
        }

        workout.ChangeNotes(request.Notes?.Length > 2000 ? request.Notes[..2000] : request.Notes);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await book.ResponseAsync(workout, me, cancellationToken));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteWorkoutAsync(Guid id, ICurrentUser user, TrainingDbContext db, CancellationToken cancellationToken)
    {
        var me = Me(user).OwnerUserId;
        var deleted = await db.Workouts.Where(w => w.Id == id && w.UserId == me).ExecuteDeleteAsync(cancellationToken); // exercises and sets cascade
        return deleted == 0 ? TrainingErrors.WorkoutNotFound.ToProblem() : TypedResults.NoContent();
    }

    private static async Task<Ok<List<BodyMeasurementResponse>>> MeasurementsAsync(ICurrentUser user, TrainingDbContext db, CancellationToken cancellationToken)
    {
        var me = Me(user).OwnerUserId;
        var rows = await db.BodyMeasurements.AsNoTracking().Where(m => m.UserId == me)
            .OrderByDescending(m => m.Date).ThenByDescending(m => m.Id).ToListAsync(cancellationToken);
        return TypedResults.Ok(rows.Select(Response).ToList());
    }

    private static async Task<Created<BodyMeasurementResponse>> AddMeasurementAsync(
        BodyMeasurementRequest request, ICurrentUser user, TrainingDbContext db, CancellationToken cancellationToken)
    {
        var measurement = BodyMeasurement.Record(
            Me(user).OwnerUserId, request.Date, Logbook.Grams(request.WeightKg),
            request.BodyFatPercent is { } fat ? (int)Math.Round(fat * 10, MidpointRounding.AwayFromZero) : null, request.Notes);
        db.BodyMeasurements.Add(measurement);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/me/body-measurements/{measurement.Id}", Response(measurement));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteMeasurementAsync(Guid id, ICurrentUser user, TrainingDbContext db, CancellationToken cancellationToken)
    {
        var me = Me(user).OwnerUserId;
        return await db.BodyMeasurements.Where(m => m.Id == id && m.UserId == me).ExecuteDeleteAsync(cancellationToken) == 0
            ? TrainingErrors.MeasurementNotFound.ToProblem()
            : TypedResults.NoContent();
    }

    private static BodyMeasurementResponse Response(BodyMeasurement m) =>
        new(m.Id, m.Date, Logbook.Kg(m.WeightGrams), m.BodyFatPerMille is { } f ? f / 10m : null, m.Notes);
}

/// <summary>
/// The trainer's way into a member's logbook (#183): only while the member is assigned to them now (semi-personal or
/// personal). A new trainer sees the whole history; the old one loses access the moment the assignment ends.
/// </summary>
internal sealed class Trainer(ITenantContext tenant, ITenancyApi tenancy, IBillingApi billing, ICurrentUser user, TimeProvider clock)
{
    public async Task<Logger?> ForAsync(Guid memberGymUserId, CancellationToken cancellationToken)
    {
        if (tenant.GymUserId is not { } me || user.UserId is not { } myUserId
            || await tenancy.GetGymUserAsync(tenant.GymId!.Value, memberGymUserId, cancellationToken) is not { } member)
        {
            return null;
        }

        var mode = await billing.GetTrainingWithAsync(me, memberGymUserId, clock.GetUtcNow(), cancellationToken);
        return mode is null ? null : new Logger(member.UserId, myUserId, me, Enum.Parse<TrainingMode>(mode));
    }
}
