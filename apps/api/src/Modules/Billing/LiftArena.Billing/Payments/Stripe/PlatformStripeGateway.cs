using Microsoft.Extensions.Options;
using Stripe;
using Stripe.Checkout;

namespace LiftArena.Billing.Payments.Stripe;

/// <summary>A subscription on LiftArena's own Stripe account (a gym paying for LiftArena).</summary>
internal sealed record PlatformSubscriptionState(
    string SubscriptionRef, string? CustomerRef, string Status, string? PriceRef, DateTimeOffset? CurrentPeriodEnd, bool CancelAtPeriodEnd,
    IReadOnlyDictionary<string, string> Metadata);

/// <summary>
/// Calls to Stripe on LiftArena's own account (#38: gyms paying LiftArena), kept apart from <see cref="IStripeGateway"/>,
/// whose calls all run on a gym's connected account. No Stripe-Account header here.
/// </summary>
internal interface IPlatformStripeGateway
{
    Task<string> CreateCustomerAsync(Guid gymId, string gymName, string? email, CancellationToken cancellationToken);

    Task<string> CreateProductAsync(string planCode, string name, CancellationToken cancellationToken);

    Task<string> CreatePriceAsync(string productRef, long amount, string currency, string interval, CancellationToken cancellationToken);

    /// <summary>A Stripe Checkout page for a subscription to <paramref name="priceRef"/>; the gym ID goes into the subscription's metadata.</summary>
    Task<Uri> CreateCheckoutAsync(string customerRef, string priceRef, Guid gymId, Uri successUrl, Uri cancelUrl, CancellationToken cancellationToken);

    /// <summary>Stripe's billing portal (change plan, card, invoices, cancel), configured in the Stripe dashboard.</summary>
    Task<Uri> CreatePortalAsync(string customerRef, Uri returnUrl, CancellationToken cancellationToken);

    Task<PlatformSubscriptionState> GetSubscriptionAsync(string subscriptionRef, CancellationToken cancellationToken);

    /// <summary>The subscription a completed Checkout session created (null if none).</summary>
    Task<string?> GetCheckoutSubscriptionAsync(string sessionRef, CancellationToken cancellationToken);
}

internal sealed class PlatformStripeGateway(IOptions<StripeOptions> options) : IPlatformStripeGateway
{
    private readonly StripeClient _client = new(options.Value.SecretKey);

    public async Task<string> CreateCustomerAsync(Guid gymId, string gymName, string? email, CancellationToken cancellationToken) =>
        (await new CustomerService(_client).CreateAsync(
            new CustomerCreateOptions { Name = gymName, Email = email, Metadata = new Dictionary<string, string> { [StripeMetadata.GymId] = gymId.ToString() } },
            new RequestOptions { IdempotencyKey = $"platform-customer-{gymId}" },
            cancellationToken)).Id;

    public async Task<string> CreateProductAsync(string planCode, string name, CancellationToken cancellationToken) =>
        (await new ProductService(_client).CreateAsync(
            new ProductCreateOptions { Name = $"LiftArena {name}", Metadata = new Dictionary<string, string> { ["platform_plan"] = planCode } },
            new RequestOptions { IdempotencyKey = $"platform-product-{planCode}" },
            cancellationToken)).Id;

    public async Task<string> CreatePriceAsync(string productRef, long amount, string currency, string interval, CancellationToken cancellationToken) =>
        (await new PriceService(_client).CreateAsync(
            new PriceCreateOptions { Product = productRef, UnitAmount = amount, Currency = currency.ToLowerInvariant(), Recurring = new PriceRecurringOptions { Interval = interval } },
            new RequestOptions { IdempotencyKey = $"platform-price-{productRef}-{amount}-{currency}-{interval}" },
            cancellationToken)).Id;

    public async Task<Uri> CreateCheckoutAsync(string customerRef, string priceRef, Guid gymId, Uri successUrl, Uri cancelUrl, CancellationToken cancellationToken)
    {
        var metadata = new Dictionary<string, string> { [StripeMetadata.GymId] = gymId.ToString() };
        var session = await new SessionService(_client).CreateAsync(
            new SessionCreateOptions
            {
                Mode = "subscription",
                Customer = customerRef,
                ClientReferenceId = gymId.ToString(),
                LineItems = [new SessionLineItemOptions { Price = priceRef, Quantity = 1 }],
                SubscriptionData = new SessionSubscriptionDataOptions { Metadata = metadata },
                Metadata = metadata,
                SuccessUrl = successUrl.ToString(),
                CancelUrl = cancelUrl.ToString(),
            },
            cancellationToken: cancellationToken);
        return new Uri(session.Url);
    }

    public async Task<Uri> CreatePortalAsync(string customerRef, Uri returnUrl, CancellationToken cancellationToken) =>
        new((await new global::Stripe.BillingPortal.SessionService(_client).CreateAsync(
            new global::Stripe.BillingPortal.SessionCreateOptions { Customer = customerRef, ReturnUrl = returnUrl.ToString() },
            cancellationToken: cancellationToken)).Url);

    public async Task<PlatformSubscriptionState> GetSubscriptionAsync(string subscriptionRef, CancellationToken cancellationToken)
    {
        var subscription = await new SubscriptionService(_client).GetAsync(subscriptionRef, cancellationToken: cancellationToken);
        var item = subscription.Items?.Data?.FirstOrDefault();
        return new PlatformSubscriptionState(
            subscription.Id, subscription.CustomerId, subscription.Status, item?.Price?.Id,
            item is null ? null : new DateTimeOffset(item.CurrentPeriodEnd, TimeSpan.Zero), subscription.CancelAtPeriodEnd,
            subscription.Metadata ?? new Dictionary<string, string>());
    }

    public async Task<string?> GetCheckoutSubscriptionAsync(string sessionRef, CancellationToken cancellationToken) =>
        (await new SessionService(_client).GetAsync(sessionRef, cancellationToken: cancellationToken)).SubscriptionId;
}
