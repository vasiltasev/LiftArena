using LiftArena.SharedKernel.Authorization;
using LiftArena.Tenancy.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Tenancy.Features;

/// <summary>
/// <c>Done</c> / <c>Todo</c>, or <c>ComingSoon</c> for steps whose feature isn't built yet (they turn into Todo as
/// their issues land, without changes to the apps).
/// </summary>
internal enum OnboardingStepStatus
{
    Done,
    Todo,
    ComingSoon,
}

/// <param name="Key">Stable name the apps translate and link to the wizard step: details, branding, location, catalog, payments, waiver, staff.</param>
internal sealed record OnboardingStep(string Key, OnboardingStepStatus Status);

/// <param name="Completed">All available steps done: the dashboard hides the checklist.</param>
internal sealed record OnboardingResponse(IReadOnlyList<OnboardingStep> Steps, bool Completed);

/// <summary>
/// The setup checklist (#22) on the owner's dashboard, in the wizard's order. Worked out from the data each time
/// instead of storing progress: it can never disagree with what the gym actually has (a deleted location makes the step
/// Todo again).
/// </summary>
internal static class OnboardingEndpoints
{
    public static void Map(RouteGroupBuilder gym) =>
        gym.MapGet("/onboarding", GetAsync).WithName("GetOnboarding").WithSummary("Setup checklist").WithTags("Gym")
            .RequirePermission(Permissions.OnboardingRead);

    private static async Task<Ok<OnboardingResponse>> GetAsync(TenancyDbContext db, CancellationToken cancellationToken)
    {
        var brandingSaved = await db.Brandings.AnyAsync(cancellationToken);
        var hasLocation = await db.Locations.AnyAsync(l => l.IsActive, cancellationToken);

        OnboardingStep[] steps =
        [
            new("details", OnboardingStepStatus.Done), // the gym exists, so its details were given
            new("branding", brandingSaved ? OnboardingStepStatus.Done : OnboardingStepStatus.Todo),
            new("location", hasLocation ? OnboardingStepStatus.Done : OnboardingStepStatus.Todo),
            new("catalog", OnboardingStepStatus.ComingSoon),  // services, offers, starter template: #30, #31
            new("payments", OnboardingStepStatus.ComingSoon), // Stripe or manual only: #33, #34
            new("waiver", OnboardingStepStatus.ComingSoon),   // #39
            new("staff", OnboardingStepStatus.ComingSoon),    // invitations, and "skip": #26
        ];

        return TypedResults.Ok(new OnboardingResponse(steps, steps.All(s => s.Status != OnboardingStepStatus.Todo)));
    }
}
