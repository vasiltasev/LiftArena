using LiftArena.SharedKernel.Authorization;
using FluentValidation;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LiftArena.Tenancy.Features;

internal sealed record CreateGymRequest(string Name, string Slug, string DefaultTimeZone, string DefaultLanguage);

internal sealed record GymResponse(
    Guid Id, string Slug, string Name, string? Tagline, string DefaultTimeZone, string Currency, string DefaultLanguage,
    GymStatus Status, DateTimeOffset? TrialEndsAt)
{
    public static GymResponse From(Gym g) =>
        new(g.Id, g.Slug, g.Name, g.Tagline, g.DefaultTimeZone, g.Currency, g.DefaultLanguage, g.Status, g.TrialEndsAt);
}

/// <param name="Reason">Why not: <c>invalid</c>, <c>reserved</c> or <c>taken</c>; null when available.</param>
internal sealed record SlugAvailabilityResponse(string Slug, bool Available, string? Reason);

internal sealed class CreateGymValidator : AbstractValidator<CreateGymRequest>
{
    public CreateGymValidator()
    {
        RuleFor(r => r.Name).Must(n => !string.IsNullOrWhiteSpace(n)).WithErrorCode("common.required")
            .MaximumLength(100).WithErrorCode("common.too_long");
        RuleFor(r => r.Slug).Must(GymSlug.HasValidFormat).WithErrorCode(TenancyErrors.SlugInvalid);

        // A separate rule: a .When() at the end of a chain applies to every rule before it, which would skip the format check.
        RuleFor(r => r.Slug).Must(s => !GymSlug.IsReserved(s)).WithErrorCode(TenancyErrors.SlugReserved).When(r => GymSlug.HasValidFormat(r.Slug));
        RuleFor(r => r.DefaultTimeZone).Must(LocationRules.IsIanaTimeZone).WithErrorCode(TenancyErrors.TimeZoneInvalid);
        RuleFor(r => r.DefaultLanguage).Must(l => Gym.Languages.Contains(l)).WithErrorCode(TenancyErrors.LanguageInvalid);
    }
}

/// <summary>
/// Self-serve onboarding, step 1 (#22, flow 1): any signed-in person creates a gym. They become its Owner, the gym
/// starts a 14-day trial with no card, and its settings start from the defaults. These routes are under /gyms but
/// outside the /gyms/{gymId} group, because there is no gym (tenant) yet.
/// </summary>
internal static class CreateGymEndpoints
{
    public static void Map(RouteGroupBuilder gyms)
    {
        gyms.MapPost("/", CreateAsync).WithName("CreateGym").RefuseInDemo().WithSummary("Create a gym (starts a 14-day trial, you become its Owner)")
            .WithValidation<CreateGymRequest>().RequireRateLimiting(RateLimitPolicies.CreateGym)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // A literal segment: routing prefers it over the {gymId:guid} group, and it isn't a guid anyway.
        gyms.MapGet("/slug-availability", CheckSlugAsync).WithName("CheckGymSlug")
            .WithSummary("Whether an address /g/{slug} is free (while typing in the wizard)");
    }

    private static async Task<Results<Created<GymResponse>, ProblemHttpResult>> CreateAsync(
        CreateGymRequest request, ICurrentUser currentUser, TenantContext tenant, TenancyDbContext db, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId!.Value;
        var now = clock.GetUtcNow();

        // Read through the "own rows" policy (no gym selected yet): gyms this person owns that never left the trial.
        var trialGyms = await OwnGymUsers.Of(db, userId)
            .Where(g => g.Roles.Any(r => r.Role == GymRole.Owner))
            .Join(db.Gyms, gymUser => gymUser.GymId, gym => gym.Id, (_, gym) => gym)
            .CountAsync(gym => gym.Status == GymStatus.Trial, cancellationToken);
        if (trialGyms >= Gym.MaxTrialGymsPerOwner)
        {
            return TenancyErrors.TooManyTrialGyms.ToProblem();
        }

        if (await db.Gyms.AnyAsync(g => g.Slug == request.Slug, cancellationToken))
        {
            return TenancyErrors.SlugTaken.ToProblem();
        }

        var gym = Gym.StartTrial(request.Slug, request.Name, tagline: null, request.DefaultTimeZone, request.DefaultLanguage, now);

        // Row-level security only lets the app write rows of the selected gym. The new gym becomes the selected one
        // before saving; the connection for SaveChanges is opened after this, so Postgres sees the new gym's ID.
        tenant.SelectGym(gym.Id);

        var owner = GymUser.Join(gym.Id, userId, now);
        owner.AddRole(GymRole.Owner);
        db.Gyms.Add(gym);
        db.GymUsers.Add(owner);
        db.Settings.Add(GymSettings.Defaults(gym.Id));

        try
        {
            await db.SaveChangesAsync(cancellationToken); // gym, owner, role, settings and GymCreated: one transaction
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return TenancyErrors.SlugTaken.ToProblem(); // someone took the same address a moment earlier
        }

        return TypedResults.Created($"/api/v1/gyms/{gym.Id}", GymResponse.From(gym));
    }

    /// <summary>[AsParameters] isn't needed for one value: a simple parameter binds from the query string by name.</summary>
    private static async Task<Ok<SlugAvailabilityResponse>> CheckSlugAsync(string slug, TenancyDbContext db, CancellationToken cancellationToken)
    {
        slug = slug.Trim();
        string? reason = !GymSlug.HasValidFormat(slug) ? "invalid"
            : GymSlug.IsReserved(slug) ? "reserved"
            : await db.Gyms.AnyAsync(g => g.Slug == slug, cancellationToken) ? "taken"
            : null;
        return TypedResults.Ok(new SlugAvailabilityResponse(slug, reason is null, reason));
    }
}
