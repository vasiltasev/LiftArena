using FluentValidation;
using LiftArena.Billing.Contracts;
using LiftArena.Billing.Domain;
using LiftArena.Billing.Payments;
using LiftArena.Billing.Payments.Stripe;
using LiftArena.Billing.Persistence;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LiftArena.Billing.Features;

/// <param name="MaxLocations">Null = unlimited.</param>
internal sealed record PlatformPlanResponse(
    string Code, string Name, Money MonthlyPrice, Money YearlyPrice, int? MaxLocations, int? MaxActiveMembers, int SmsMonthlyQuota, string AnalyticsLevel)
{
    public static PlatformPlanResponse From(PlatformPlan p) =>
        new(p.Code, p.Name, p.MonthlyPrice, p.YearlyPrice, p.MaxLocations, p.MaxActiveMembers, p.SmsMonthlyQuota, p.AnalyticsLevel);
}

/// <param name="GymStatus">Trial, Active, PastDue, Suspended or Cancelled (Suspended / Cancelled / ended trial = read-only).</param>
/// <param name="PlanCode">The paid plan, if any (limits follow <see cref="Limits"/>: a trial gets Business limits).</param>
/// <param name="CardsAvailable">Stripe is configured on this server (Checkout works).</param>
/// <param name="CanOpenPortal">A Stripe customer exists: the billing portal can be opened.</param>
internal sealed record GymSubscriptionResponse(
    GymStatus GymStatus, DateTimeOffset? TrialEndsAt, DateTimeOffset? PaidUntil, string? PlanCode, PlatformInterval? Interval, PaymentProviderKind? Provider,
    GymSubscriptionStatus? Status, DateTimeOffset? CurrentPeriodEnd, bool CancelAtPeriodEnd, PlatformLimits Limits, GymUsage Usage, bool CardsAvailable,
    bool CanOpenPortal);

internal sealed record PlatformCheckoutRequest(string PlanCode, PlatformInterval Interval);

internal sealed record RedirectResponse(Uri Url);

/// <param name="PaidUntil">The gym's local date: it works until the end of that day.</param>
internal sealed record ManualPlatformPaymentRequest(string PlanCode, PlatformInterval Interval, DateOnly PaidUntil);

internal sealed record AdminGymResponse(
    Guid GymId, string Slug, string Name, GymStatus Status, DateTimeOffset? TrialEndsAt, DateTimeOffset? PaidUntil, DateTimeOffset CreatedAt,
    string? PlanCode, PlatformInterval? Interval, PaymentProviderKind? Provider, GymSubscriptionStatus? SubscriptionStatus, DateTimeOffset? CurrentPeriodEnd);

internal sealed class PlatformCheckoutValidator : AbstractValidator<PlatformCheckoutRequest>
{
    public PlatformCheckoutValidator() => RuleFor(r => r.PlanCode).NotEmpty().WithErrorCode("common.required");
}

internal sealed class ManualPlatformPaymentValidator : AbstractValidator<ManualPlatformPaymentRequest>
{
    public ManualPlatformPaymentValidator() => RuleFor(r => r.PlanCode).NotEmpty().WithErrorCode("common.required");
}

/// <summary>
/// Gyms paying LiftArena (#38). Owners choose a plan in Stripe Checkout on LiftArena's own account and manage it in
/// Stripe's billing portal; nothing here is marked paid until Stripe's webhooks say so. A platform admin records bank
/// transfers ("paid until"). Checkout and portal work while the gym is read-only: that's when owners need them most.
/// </summary>
internal static class PlatformBillingEndpoints
{
    public static void Map(ApiGroups groups)
    {
        groups.Public.MapGet("/platform-plans", PlansAsync).WithName("GetPlatformPlans").WithTags("Platform billing")
            .WithSummary("LiftArena's plans for gyms, with prices and limits");

        groups.Gym.MapGet("/subscription", GetAsync).WithName("GetGymSubscription").WithTags("Platform billing")
            .WithSummary("The gym's LiftArena plan, trial, limits and usage (Owner)").RequirePermission(Permissions.BillingManage);

        groups.Gym.MapPost("/subscription/checkout", CheckoutAsync).WithName("StartPlatformCheckout").WithTags("Platform billing")
            .WithSummary("Stripe Checkout for a LiftArena plan (Owner); the plan starts from Stripe's webhook")
            .RequirePermission(Permissions.BillingManage).WithValidation<PlatformCheckoutRequest>().AllowWhenGymReadOnly()
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        groups.Gym.MapPost("/subscription/portal", PortalAsync).WithName("OpenBillingPortal").WithTags("Platform billing")
            .WithSummary("Stripe's billing portal: change plan or card, invoices, cancel (Owner)")
            .RequirePermission(Permissions.BillingManage).AllowWhenGymReadOnly().ProducesProblem(StatusCodes.Status409Conflict);

        groups.Admin.MapGet("/gyms", AdminListAsync).WithName("AdminGetGyms").WithTags("Admin").WithSummary("Every gym with its plan and status");

        groups.Admin.MapPost("/gyms/{gymId:guid}/manual-payment", AdminManualPaymentAsync).WithName("AdminRecordPlatformPayment").WithTags("Admin")
            .WithSummary("Record a bank transfer: the gym is on the plan until the given day").WithValidation<ManualPlatformPaymentRequest>()
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<Ok<List<PlatformPlanResponse>>> PlansAsync(BillingDbContext db, CancellationToken cancellationToken) =>
        TypedResults.Ok((await db.PlatformPlans.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.SortOrder).ToListAsync(cancellationToken))
            .Select(PlatformPlanResponse.From).ToList());

    private static async Task<Ok<GymSubscriptionResponse>> GetAsync(
        ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, PlatformSubscriptions platform, IOptions<StripeOptions> stripe, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        var gym = (await tenancy.GetGymStatusAsync(gymId, cancellationToken))!;
        var subscription = await db.GymSubscriptions.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        var plans = await db.PlatformPlans.AsNoTracking().ToListAsync(cancellationToken);
        var paid = subscription is { Status: not GymSubscriptionStatus.Incomplete } ? plans.Single(p => p.Id == subscription.PlatformPlanId) : null;
        return TypedResults.Ok(new GymSubscriptionResponse(
            gym.Status, gym.TrialEndsAt, gym.PaidUntil, paid?.Code, paid is null ? null : subscription!.Interval, paid is null ? null : subscription!.Provider,
            paid is null ? null : subscription!.Status, subscription?.CurrentPeriodEnd, subscription?.CancelAtPeriodEnd ?? false,
            await platform.LimitsAsync(gymId, cancellationToken), await tenancy.GetUsageAsync(gymId, cancellationToken), stripe.Value.IsConfigured,
            stripe.Value.IsConfigured && subscription?.StripeCustomerRef is not null));
    }

    private static async Task<Results<Ok<RedirectResponse>, ProblemHttpResult>> CheckoutAsync(
        PlatformCheckoutRequest request, ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, PlatformSubscriptions platform, IServiceProvider services,
        IOptions<StripeOptions> stripe, IOptions<BillingWebOptions> web, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        if (!stripe.Value.IsConfigured)
        {
            return BillingErrors.PlatformCardsUnavailable.ToProblem();
        }

        var code = request.PlanCode.Trim().ToLowerInvariant();
        if (await db.PlatformPlans.FirstOrDefaultAsync(p => p.Code == code && p.IsActive, cancellationToken) is not { } plan)
        {
            return BillingErrors.PlatformPlanNotFound.ToProblem();
        }

        var subscription = await db.GymSubscriptions.FirstOrDefaultAsync(cancellationToken);
        if (subscription?.PaysByCard == true)
        {
            return BillingErrors.PlatformAlreadySubscribed.ToProblem(); // change plans in the billing portal
        }

        var gateway = services.GetRequiredService<IPlatformStripeGateway>();
        if (subscription is null)
        {
            subscription = GymSubscription.For(gymId, plan.Id);
            db.GymSubscriptions.Add(subscription);
        }

        if (subscription.StripeCustomerRef is null)
        {
            var gym = (await tenancy.GetGymByIdAsync(gymId, cancellationToken))!;
            subscription.LinkCustomer(await gateway.CreateCustomerAsync(gymId, gym.Name, null, cancellationToken));
            await db.SaveChangesAsync(cancellationToken);
        }

        var priceRef = await platform.PriceRefAsync(gateway, plan, request.Interval, cancellationToken);
        var back = new Uri(web.Value.WebBaseUrl, "/dashboard/settings/subscription");
        var url = await gateway.CreateCheckoutAsync(subscription.StripeCustomerRef!, priceRef, gymId, new Uri(back, "?checkout=done"), back, cancellationToken);
        return TypedResults.Ok(new RedirectResponse(url));
    }

    private static async Task<Results<Ok<RedirectResponse>, ProblemHttpResult>> PortalAsync(
        BillingDbContext db, IServiceProvider services, IOptions<StripeOptions> stripe, IOptions<BillingWebOptions> web, CancellationToken cancellationToken)
    {
        var subscription = await db.GymSubscriptions.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        if (!stripe.Value.IsConfigured || subscription?.StripeCustomerRef is not { } customerRef)
        {
            return BillingErrors.PlatformNoCustomer.ToProblem();
        }

        var url = await services.GetRequiredService<IPlatformStripeGateway>().CreatePortalAsync(customerRef, new Uri(web.Value.WebBaseUrl, "/dashboard/settings/subscription"), cancellationToken);
        return TypedResults.Ok(new RedirectResponse(url));
    }

    private static async Task<Ok<List<AdminGymResponse>>> AdminListAsync(ITenancyApi tenancy, IServiceScopeFactory scopes, CancellationToken cancellationToken)
    {
        var gyms = await tenancy.GetAllGymsAsync(cancellationToken);
        var result = new List<AdminGymResponse>(gyms.Count);
        foreach (var gym in gyms)
        {
            // Subscriptions are tenant rows: each gym is read with that gym selected (fine for a platform admin's list).
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym.Id);
            result.Add(await AdminRowAsync(scope.ServiceProvider.GetRequiredService<BillingDbContext>(), gym, cancellationToken));
        }

        return TypedResults.Ok(result);
    }

    private static async Task<Results<Ok<AdminGymResponse>, ProblemHttpResult>> AdminManualPaymentAsync(
        Guid gymId, ManualPlatformPaymentRequest request, TenantContext tenant, BillingDbContext db, ITenancyApi tenancy, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await tenancy.GetGymByIdAsync(gymId, cancellationToken) is not { } gym)
        {
            return BillingErrors.PlatformGymNotFound.ToProblem();
        }

        var code = request.PlanCode.Trim().ToLowerInvariant();
        if (await db.PlatformPlans.FirstOrDefaultAsync(p => p.Code == code && p.IsActive, cancellationToken) is not { } plan)
        {
            return BillingErrors.PlatformPlanNotFound.ToProblem();
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(gym.DefaultTimeZone);
        if (request.PaidUntil < GymTime.Today(clock.GetUtcNow(), zone))
        {
            return BillingErrors.PlatformPaidUntilInvalid.ToProblem();
        }

        tenant.SelectGym(gymId); // row-level security: this gym's subscription
        var subscription = await db.GymSubscriptions.FirstOrDefaultAsync(cancellationToken);
        if (subscription?.PaysByCard == true)
        {
            return BillingErrors.PlatformAlreadySubscribed.ToProblem(); // cancel the card subscription first
        }

        if (subscription is null)
        {
            subscription = GymSubscription.For(gymId, plan.Id);
            db.GymSubscriptions.Add(subscription);
        }

        var paidUntil = GymTime.LocalMidnight(request.PaidUntil.AddDays(1), zone); // works until the end of that day
        subscription.PaidByTransfer(plan.Id, request.Interval, paidUntil);
        await db.SaveChangesAsync(cancellationToken);
        await tenancy.SetPlatformStatusAsync(gymId, PlatformStatus.Active, paidUntil, cancellationToken);
        return TypedResults.Ok(await AdminRowAsync(db, (await tenancy.GetGymStatusAsync(gymId, cancellationToken))!, cancellationToken));
    }

    private static async Task<AdminGymResponse> AdminRowAsync(BillingDbContext db, GymAdminSummary gym, CancellationToken cancellationToken)
    {
        var subscription = await db.GymSubscriptions.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        var plan = subscription is null ? null : await db.PlatformPlans.AsNoTracking().SingleAsync(p => p.Id == subscription.PlatformPlanId, cancellationToken);
        return new AdminGymResponse(
            gym.Id, gym.Slug, gym.Name, gym.Status, gym.TrialEndsAt, gym.PaidUntil, gym.CreatedAt,
            plan?.Code, subscription?.Interval, subscription?.Provider, subscription?.Status, subscription?.CurrentPeriodEnd);
    }
}
