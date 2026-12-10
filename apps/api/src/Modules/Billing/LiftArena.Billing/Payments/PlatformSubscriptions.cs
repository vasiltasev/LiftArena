using LiftArena.Billing.Contracts;
using LiftArena.Billing.Domain;
using LiftArena.Billing.Payments.Stripe;
using LiftArena.Billing.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.Billing.Payments;

/// <summary>
/// Gyms paying LiftArena (#38): plan limits, Stripe prices for the plans, and keeping a gym's subscription in step with
/// Stripe. Every platform webhook (Checkout completed, subscription created / updated / deleted, invoice paid / failed)
/// ends in <see cref="SyncAsync"/>, which reads the subscription back from Stripe and writes what it says: one idempotent
/// path instead of a different rule per event, and events arriving out of order can't leave an old state behind.
/// </summary>
internal sealed class PlatformSubscriptions(BillingDbContext db, TenantContext tenant, ITenancyApi tenancy, IServiceProvider services, IServiceScopeFactory scopes, TimeProvider clock)
{
    public async Task<PlatformLimits> LimitsAsync(Guid gymId, CancellationToken cancellationToken)
    {
        // Own scope with the gym selected: callable from any module and any request (row-level security on subscriptions).
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var gymDb = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var plans = await gymDb.PlatformPlans.AsNoTracking().ToListAsync(cancellationToken);
        var subscription = await gymDb.GymSubscriptions.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        var gym = await tenancy.GetGymStatusAsync(gymId, cancellationToken);
        var plan = PlanOf(plans, gym, subscription, clock.GetUtcNow());
        return new PlatformLimits(plan.Code, plan.MaxLocations, plan.MaxActiveMembers, plan.SmsMonthlyQuota, plan.AnalyticsLevel);
    }

    /// <summary>
    /// A paid plan (card or bank transfer) sets the limits. Without one the gym is on trial (Business limits, so owners can
    /// try everything), a demo gym, or read-only (it can't add anything anyway): Business limits too.
    /// </summary>
    public static PlatformPlan PlanOf(IReadOnlyList<PlatformPlan> plans, GymAdminSummary? gym, GymSubscription? subscription, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plans);
        return subscription is not null && subscription.IsPaidAt(now) && gym?.Status != GymStatus.Trial
            ? plans.Single(p => p.Id == subscription.PlatformPlanId)
            : plans.Single(p => p.Code == PlatformPlan.Business);
    }

    /// <summary>The plan's Stripe price for the interval, created on LiftArena's account the first time it's needed.</summary>
    public async Task<string> PriceRefAsync(IPlatformStripeGateway gateway, PlatformPlan plan, PlatformInterval interval, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.PriceRefFor(interval) is { } existing)
        {
            return existing;
        }

        if (plan.StripeProductRef is null)
        {
            plan.LinkProduct(await gateway.CreateProductAsync(plan.Code, plan.Name, cancellationToken));
        }

        var price = plan.PriceFor(interval);
        plan.LinkPrice(interval, await gateway.CreatePriceAsync(plan.StripeProductRef!, price.Amount, price.Currency, interval == PlatformInterval.Year ? "year" : "month", cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        return plan.PriceRefFor(interval)!;
    }

    /// <summary>Reads the subscription back from Stripe and writes it to the gym's subscription and status.</summary>
    public async Task SyncAsync(string subscriptionRef, CancellationToken cancellationToken)
    {
        var state = await services.GetRequiredService<IPlatformStripeGateway>().GetSubscriptionAsync(subscriptionRef, cancellationToken);
        if (!state.Metadata.TryGetValue(StripeMetadata.GymId, out var gymText) || !Guid.TryParse(gymText, out var gymId))
        {
            return; // not created by LiftArena's Checkout
        }

        var plans = await db.PlatformPlans.ToListAsync(cancellationToken);
        var plan = plans.FirstOrDefault(p => p.StripeMonthlyPriceRef == state.PriceRef || p.StripeYearlyPriceRef == state.PriceRef);
        if (plan is null)
        {
            return; // a price LiftArena doesn't know
        }

        var status = state.Status switch
        {
            "active" or "trialing" => GymSubscriptionStatus.Active,
            "past_due" or "unpaid" => GymSubscriptionStatus.PastDue,
            "canceled" or "incomplete_expired" => GymSubscriptionStatus.Cancelled,
            _ => GymSubscriptionStatus.Incomplete,
        };

        tenant.SelectGym(gymId);
        var subscription = await db.GymSubscriptions.FirstOrDefaultAsync(cancellationToken);
        if (subscription is null)
        {
            subscription = GymSubscription.For(gymId, plan.Id);
            db.GymSubscriptions.Add(subscription);
        }
        else if (subscription.StripeSubscriptionRef is { } current && current != state.SubscriptionRef && status == GymSubscriptionStatus.Cancelled)
        {
            return; // an older subscription ended; the gym has a newer one
        }

        if (state.CustomerRef is not null)
        {
            subscription.LinkCustomer(state.CustomerRef);
        }

        var interval = plan.StripeYearlyPriceRef == state.PriceRef ? PlatformInterval.Year : PlatformInterval.Month;
        subscription.SyncFromStripe(plan.Id, interval, state.SubscriptionRef, status, state.CurrentPeriodEnd, state.CancelAtPeriodEnd);
        await db.SaveChangesAsync(cancellationToken);

        if (status != GymSubscriptionStatus.Incomplete)
        {
            var platformStatus = status switch
            {
                GymSubscriptionStatus.Active => PlatformStatus.Active,
                GymSubscriptionStatus.PastDue => PlatformStatus.PastDue,
                _ => PlatformStatus.Cancelled,
            };
            await tenancy.SetPlatformStatusAsync(gymId, platformStatus, null, cancellationToken);
        }
    }
}
