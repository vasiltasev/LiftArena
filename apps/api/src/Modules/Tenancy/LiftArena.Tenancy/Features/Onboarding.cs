using LiftArena.Billing.Contracts;
using LiftArena.Waivers.Contracts;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Domain;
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
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/onboarding", GetAsync).WithName("GetOnboarding").WithSummary("Setup checklist").WithTags("Gym")
            .RequirePermission(Permissions.OnboardingRead);

        gym.MapPost("/onboarding/payments/manual-only", ManualPaymentsOnlyAsync).WithName("ChooseManualPaymentsOnly")
            .WithSummary("\"Cash and bank transfer only\": completes the checklist's payments step without Stripe").WithTags("Gym")
            .RequirePermission(Permissions.BillingManage);

        gym.MapPost("/onboarding/staff/skip", SkipStaffAsync).WithName("SkipStaffStep")
            .WithSummary("\"No staff to invite\": completes the checklist's staff step").WithTags("Gym").RequirePermission(Permissions.GymEdit);
    }

    private static async Task<NoContent> ManualPaymentsOnlyAsync(ITenantContext tenant, TenancyDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var gym = await db.Gyms.SingleAsync(g => g.Id == tenant.GymId, cancellationToken);
        gym.ChooseManualPaymentsOnly(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> SkipStaffAsync(ITenantContext tenant, TenancyDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var gym = await db.Gyms.SingleAsync(g => g.Id == tenant.GymId, cancellationToken);
        gym.SkipStaffStep(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<OnboardingResponse>> GetAsync(
        ITenantContext tenant, TenancyDbContext db, IBillingApi billing, IWaiversApi waivers, CancellationToken cancellationToken)
    {
        var hasWaiver = await waivers.HasPublishedAsync(tenant.GymId!.Value, cancellationToken);
        var hasOffers = await billing.HasActiveOffersAsync(tenant.GymId!.Value, cancellationToken);
        var brandingSaved = await db.Brandings.AnyAsync(cancellationToken);
        var hasLocation = await db.Locations.AnyAsync(l => l.IsActive, cancellationToken);

        // Done when card payments work, or the owner chose cash and bank transfer only.
        var paymentsDone = await billing.CardPaymentsReadyAsync(cancellationToken)
            || await db.Gyms.AnyAsync(g => g.Id == tenant.GymId && g.ManualPaymentsOnlyAt != null, cancellationToken);

        // Done once anyone was invited, someone besides the owners is on the staff, or the owner skipped it (solo gym).
        var staffDone = await db.Gyms.AnyAsync(g => g.Id == tenant.GymId && g.StaffStepSkippedAt != null, cancellationToken)
            || await db.StaffInvitations.AnyAsync(cancellationToken)
            || await db.GymUsers.AnyAsync(g => g.Roles.Any(r => r.Role != GymRole.Owner && r.Role != GymRole.Member), cancellationToken);

        OnboardingStep[] steps =
        [
            new("details", OnboardingStepStatus.Done), // the gym exists, so its details were given
            new("branding", brandingSaved ? OnboardingStepStatus.Done : OnboardingStepStatus.Todo),
            new("location", hasLocation ? OnboardingStepStatus.Done : OnboardingStepStatus.Todo),
            new("catalog", hasOffers ? OnboardingStepStatus.Done : OnboardingStepStatus.Todo),
            new("payments", paymentsDone ? OnboardingStepStatus.Done : OnboardingStepStatus.Todo),
            new("waiver", hasWaiver ? OnboardingStepStatus.Done : OnboardingStepStatus.Todo),
            new("staff", staffDone ? OnboardingStepStatus.Done : OnboardingStepStatus.Todo),
        ];

        return TypedResults.Ok(new OnboardingResponse(steps, steps.All(s => s.Status != OnboardingStepStatus.Todo)));
    }
}
