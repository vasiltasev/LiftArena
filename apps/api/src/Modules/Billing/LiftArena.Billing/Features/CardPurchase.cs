using LiftArena.Billing.Domain;
using LiftArena.Billing.Payments.Stripe;
using LiftArena.Billing.Persistence;
using LiftArena.Identity.Contracts;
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

internal enum CardCheckoutMode
{
    /// <summary>A recurring offer: confirming the payment starts a Stripe subscription.</summary>
    Subscription,

    /// <summary>A one-time offer: a single payment.</summary>
    Payment,
}

/// <param name="ClientSecret">For Stripe's Payment Sheet on the phone; it confirms the payment, nothing is activated yet.</param>
/// <param name="StripeAccountRef">The gym's connected account: the app initialises Stripe with it (direct charge).</param>
internal sealed record CardPurchaseResponse(
    Guid MemberPlanId, CardCheckoutMode Mode, string ClientSecret, string StripeAccountRef, string PublishableKey, Money Total);

internal sealed record MyPaymentsResponse(IReadOnlyList<PaymentResponse> Items);

/// <param name="PromoCode">Optional; the discount applies to the offer's price, not the joining fee.</param>
/// <param name="TrainerGymUserId">Required for offers with semi-personal training (#37).</param>
internal sealed record PurchasePlanRequest(string? PromoCode, Guid? TrainerGymUserId = null);

/// <summary>What the member will pay now and later, with a promo code if given (shown before paying).</summary>
internal sealed record PlanQuoteResponse(
    Money Price, Money? DiscountedPrice, Money JoiningFee, Money FirstPayment, PromoDuration? PromoDuration, int? PromoDurationMonths);

/// <summary>
/// A member buys an offer by card (#35, flow 3). The plan is created as Incomplete and a Stripe subscription (recurring) or
/// payment (one-time) is created on the gym's own Stripe account; the app confirms it with the Payment Sheet. Only Stripe's
/// webhook then makes the plan Active and records the payment: an app saying "paid" is never enough. Idempotent: a
/// retried request returns the same checkout.
/// </summary>
internal static class CardPurchaseEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapPost("/plans/{planId:guid}/purchase", PurchaseAsync).WithName("PurchasePlan").WithTags("Memberships")
            .WithSummary("Buy an offer by card: returns the Payment Sheet's client secret (the plan activates from Stripe's webhook)")
            .RequirePermission(Permissions.PlansPurchase).WithIdempotency<BillingDbContext>()
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapGet("/plans/{planId:guid}/quote", QuoteAsync).WithName("QuotePlan").WithTags("Memberships")
            .WithSummary("The price to pay now, with a promo code if given").RequirePermission(Permissions.PlansPurchase)
            .ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapGet("/me/payments", MyPaymentsAsync).WithName("GetMyPayments").WithTags("Memberships")
            .WithSummary("My payments at this gym, newest first (receipts)").RequirePermission(Permissions.OwnPlansRead);
    }

    private static async Task<Results<Ok<PlanQuoteResponse>, ProblemHttpResult>> QuoteAsync(
        Guid planId, string? promoCode, ITenantContext tenant, BillingDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var gymUserId = tenant.GymUserId!.Value;
        if (await db.Plans.FirstOrDefaultAsync(p => p.Id == planId && p.IsActive, cancellationToken) is not { } plan)
        {
            return BillingErrors.PlanNotFound.ToProblem();
        }

        var (promo, error) = await PromoAsync(db, promoCode, plan, gymUserId, clock.GetUtcNow(), cancellationToken);
        if (error is not null)
        {
            return error.ToProblem();
        }

        var history = await db.MemberPlans.Where(m => m.GymUserId == gymUserId && m.Status != MemberPlanStatus.Incomplete && m.PlanId == plan.Id).AnyAsync(cancellationToken);
        var fee = plan.JoiningFee.Amount > 0 && !history ? plan.JoiningFee : Money.Zero(plan.Price.Currency);
        var price = promo?.Apply(plan.Price);
        return TypedResults.Ok(new PlanQuoteResponse(plan.Price, price, fee, (price ?? plan.Price) + fee, promo?.Duration, promo?.DurationMonths));
    }

    private static async Task<Results<Ok<CardPurchaseResponse>, ValidationProblem, ProblemHttpResult>> PurchaseAsync(
        Guid planId, PurchasePlanRequest? request, ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, IServiceProvider services,
        IOptions<StripeOptions> stripe, TimeProvider clock, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        var gymUserId = tenant.GymUserId!.Value;
        var now = clock.GetUtcNow();
        var account = await db.PaymentAccounts.FirstOrDefaultAsync(cancellationToken);
        if (!stripe.Value.IsConfigured || account is not { ChargesEnabled: true })
        {
            return BillingErrors.CardPaymentsUnavailable.ToProblem();
        }

        var member = await tenancy.GetGymUserAsync(gymId, gymUserId, cancellationToken);
        if (member is null || !member.Roles.Contains("Member"))
        {
            return BillingErrors.MemberNotFound.ToProblem();
        }

        if (member.Status != "Active")
        {
            return BillingErrors.MemberSuspended.ToProblem();
        }

        if (await db.Plans.FirstOrDefaultAsync(p => p.Id == planId && p.IsActive, cancellationToken) is not { } plan)
        {
            return BillingErrors.PlanNotFound.ToProblem();
        }

        var history = await db.MemberPlans.Where(m => m.GymUserId == gymUserId && m.Status != MemberPlanStatus.Incomplete).ToListAsync(cancellationToken);
        if (history.Any(m => m.PlanId == plan.Id && m.Status is not (MemberPlanStatus.Cancelled or MemberPlanStatus.Expired) && m.CurrentPeriodEnd > now))
        {
            return BillingErrors.AlreadyHavePlan.ToProblem(); // a recurring plan renews by itself; a pass runs until it ends
        }

        var (promo, promoError) = await PromoAsync(db, request?.PromoCode, plan, gymUserId, now, cancellationToken);
        if (promoError is not null)
        {
            return promoError.ToProblem();
        }

        // The joining fee only the first time this person buys this offer (same rule as at the desk).
        var joiningFee = plan.JoiningFee.Amount > 0 && history.All(m => m.PlanId != plan.Id) ? plan.JoiningFee : Money.Zero(plan.Price.Currency);
        var gateway = services.GetRequiredService<IStripeGateway>();
        var customerRef = await CustomerAsync(db, gateway, identity, account.StripeAccountRef, gymId, gymUserId, member.UserId, cancellationToken);

        var couponRef = promo is null ? null : await CouponAsync(db, gateway, account.StripeAccountRef, promo, plan.Price.Currency, cancellationToken);
        // The chosen trainer is checked and held (an Incomplete plan with a trainer counts for a while) in one transaction.
        var memberPlan = MemberPlan.StartByCard(gymId, gymUserId, plan, joiningFee, now, promo?.Id);
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            var (trainer, trainerError, trainerField) = await TrainerChoice.CheckAsync(db, tenancy, gymId, plan, request?.TrainerGymUserId, now, now, cancellationToken);
            if (trainerField is not null)
            {
                return ValidationProblems.Field(trainerField, request?.TrainerGymUserId is null ? BillingErrors.TrainerRequired : BillingErrors.TrainerInvalid);
            }

            if (trainerError is not null)
            {
                return trainerError.ToProblem();
            }

            memberPlan.ChooseTrainer(trainer);
            db.MemberPlans.Add(memberPlan);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        var metadata = new Dictionary<string, string>
        {
            [StripeMetadata.GymId] = gymId.ToString(),
            [StripeMetadata.GymUserId] = gymUserId.ToString(),
            [StripeMetadata.MemberPlanId] = memberPlan.Id.ToString(),
        };
        CardCheckout checkout;
        CardCheckoutMode mode;
        try
        {
            if (plan.BillingType == BillingType.Recurring)
            {
                var priceRef = await PriceAsync(db, gateway, account.StripeAccountRef, gymId, plan, cancellationToken);
                checkout = await gateway.CreateSubscriptionAsync(
                    account.StripeAccountRef, customerRef, priceRef, joiningFee.Amount, plan.Price.Currency, couponRef, metadata, $"purchase-{memberPlan.Id}", cancellationToken);
                memberPlan.LinkSubscription(checkout.ObjectRef);
                mode = CardCheckoutMode.Subscription;
            }
            else
            {
                metadata[StripeMetadata.Purchase] = "one_time"; // tells payment_intent.succeeded this payment is a whole purchase
                var price = promo?.Apply(plan.Price) ?? plan.Price; // one payment: the discount is simply taken off
                checkout = await gateway.CreatePaymentIntentAsync(
                    account.StripeAccountRef, customerRef, price.Amount + joiningFee.Amount, plan.Price.Currency, metadata, $"purchase-{memberPlan.Id}", cancellationToken);
                mode = CardCheckoutMode.Payment;
            }
        }
        catch
        {
            db.MemberPlans.Remove(memberPlan); // Stripe refused (or was unreachable): no half-made purchase is left behind
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(new CardPurchaseResponse(
            memberPlan.Id, mode, checkout.ClientSecret, account.StripeAccountRef, stripe.Value.PublishableKey ?? string.Empty,
            (promo?.Apply(plan.Price) ?? plan.Price) + joiningFee));
    }

    private static async Task<Ok<MyPaymentsResponse>> MyPaymentsAsync(ITenantContext tenant, BillingDbContext db, CancellationToken cancellationToken)
    {
        var payments = await db.Payments.AsNoTracking()
            .Where(p => p.GymUserId == tenant.GymUserId)
            .OrderByDescending(p => p.PaidAt).Take(100)
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(new MyPaymentsResponse([.. payments.Select(PaymentResponse.From)]));
    }

    /// <summary>
    /// The promo code if one was typed and it can be used: active, not expired, for this offer, under its limit, not used by
    /// this member before. Paid purchases count; abandoned card checkouts (Incomplete) don't.
    /// </summary>
    internal static async Task<(PromoCode? Promo, Error? Error)> PromoAsync(
        BillingDbContext db, string? typed, Plan plan, Guid gymUserId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(typed))
        {
            return (null, null);
        }

        var code = PromoCode.Normalize(typed);
        var promo = await db.PromoCodes.Include(p => p.Plans).FirstOrDefaultAsync(p => p.Code == code, cancellationToken);
        var redemptions = promo is null ? [] : await db.MemberPlans
            .Where(m => m.PromoCodeId == promo.Id && m.Status != MemberPlanStatus.Incomplete)
            .Select(m => m.GymUserId).ToListAsync(cancellationToken);
        var error = PromoRules.Check(promo, plan, now, redemptions.Count, redemptions.Contains(gymUserId));
        return error is null ? (promo, null) : (null, error);
    }

    private static async Task<string> CouponAsync(BillingDbContext db, IStripeGateway gateway, string accountRef, PromoCode promo, string currency, CancellationToken cancellationToken)
    {
        if (promo.StripeCouponRef is { } existing)
        {
            return existing;
        }

        var duration = promo.Duration switch { PromoDuration.Repeating => "repeating", PromoDuration.Forever => "forever", _ => "once" };
        promo.LinkCoupon(await gateway.CreateCouponAsync(
            accountRef, promo.Id, promo.Code, promo.PercentOff, promo.IsPercent ? null : promo.AmountOff.Amount, currency, duration, promo.DurationMonths, cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        return promo.StripeCouponRef!;
    }

    private static async Task<string> CustomerAsync(
        BillingDbContext db, IStripeGateway gateway, IIdentityApi identity, string accountRef, Guid gymId, Guid gymUserId, Guid userId, CancellationToken cancellationToken)
    {
        if (await db.StripeCustomers.FirstOrDefaultAsync(c => c.GymUserId == gymUserId, cancellationToken) is { } existing)
        {
            return existing.CustomerRef;
        }

        var contact = (await identity.GetContactsAsync([userId], cancellationToken)).Single();
        var customerRef = await gateway.CreateCustomerAsync(accountRef, gymId, gymUserId, $"{contact.FirstName} {contact.LastName}", contact.Email, cancellationToken);
        db.StripeCustomers.Add(StripeCustomer.Create(gymId, gymUserId, customerRef));
        await db.SaveChangesAsync(cancellationToken);
        return customerRef;
    }

    /// <summary>The offer's Stripe price for its current price; a changed price gets a new Stripe price (the old one stays for existing members).</summary>
    private static async Task<string> PriceAsync(BillingDbContext db, IStripeGateway gateway, string accountRef, Guid gymId, Plan plan, CancellationToken cancellationToken)
    {
        if (!plan.NeedsStripePrice)
        {
            return plan.StripePriceRef!;
        }

        if (plan.StripeProductRef is null)
        {
            plan.LinkStripeProduct(await gateway.CreateProductAsync(accountRef, gymId, plan.Id, plan.Name, cancellationToken));
        }

        var interval = plan.Interval == BillingInterval.Year ? "year" : "month";
        plan.LinkStripePrice(await gateway.CreatePriceAsync(accountRef, plan.StripeProductRef!, plan.Price.Amount, plan.Price.Currency, interval, cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        return plan.StripePriceRef!;
    }
}
