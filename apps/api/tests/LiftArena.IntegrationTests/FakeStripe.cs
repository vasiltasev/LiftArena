using System.Collections.Concurrent;
using LiftArena.Billing.Payments.Stripe;

namespace LiftArena.IntegrationTests;

/// <summary>
/// Stands in for Stripe in integration tests (no test calls the real API). Records what was created and returns what a test
/// set up for webhooks to read back. Account IDs derive from the gym, so a test can send a matching webhook.
/// </summary>
internal sealed class FakeStripe : IStripeGateway
{
    public List<Guid> AccountsCreated { get; } = [];

    public List<(string Account, Uri RefreshUrl, Uri ReturnUrl)> Links { get; } = [];

    public ConnectedAccountState State { get; set; } = new(false, false, false);

    public ConcurrentDictionary<string, (string Account, string Customer, string Price, long JoiningFee, string? Coupon, IReadOnlyDictionary<string, string> Metadata)> Subscriptions { get; } = new();

    public List<(Guid PromoCodeId, int? PercentOff, long? AmountOff, string Duration, int? Months)> Coupons { get; } = [];

    public ConcurrentDictionary<string, (string Account, long Amount, IReadOnlyDictionary<string, string> Metadata)> Intents { get; } = new();

    public ConcurrentDictionary<string, PaidInvoice> Invoices { get; } = new();

    public ConcurrentDictionary<string, PaidIntent> PaidIntents { get; } = new();

    public List<(string Product, long Amount, string? Interval)> Prices { get; } = [];

    public int CustomersCreated { get; private set; }

    public Task<string> CreateConnectedAccountAsync(Guid gymId, string gymName, string? email, CancellationToken cancellationToken)
    {
        AccountsCreated.Add(gymId);
        return Task.FromResult($"acct_{gymId:N}");
    }

    public Task<Uri> CreateOnboardingLinkAsync(string accountRef, Uri refreshUrl, Uri returnUrl, CancellationToken cancellationToken)
    {
        Links.Add((accountRef, refreshUrl, returnUrl));
        return Task.FromResult(new Uri($"https://connect.stripe.test/setup/{accountRef}/{Links.Count}"));
    }

    public Task<ConnectedAccountState> GetAccountStateAsync(string accountRef, CancellationToken cancellationToken) => Task.FromResult(State);

    public Task<string> CreateCustomerAsync(string accountRef, Guid gymId, Guid gymUserId, string name, string email, CancellationToken cancellationToken)
    {
        CustomersCreated++;
        return Task.FromResult($"cus_{gymUserId:N}");
    }

    public Task<string> CreateProductAsync(string accountRef, Guid gymId, Guid planId, string name, CancellationToken cancellationToken) =>
        Task.FromResult($"prod_{planId:N}");

    public Task<string> CreatePriceAsync(string accountRef, string productRef, long amount, string currency, string? interval, CancellationToken cancellationToken)
    {
        Prices.Add((productRef, amount, interval));
        return Task.FromResult($"price_{Prices.Count}_{amount}");
    }

    public Task<CardCheckout> CreateSubscriptionAsync(
        string accountRef, string customerRef, string priceRef, long joiningFee, string currency, string? couponRef, IReadOnlyDictionary<string, string> metadata,
        string idempotencyKey, CancellationToken cancellationToken)
    {
        var id = $"sub_{idempotencyKey}";
        Subscriptions[id] = (accountRef, customerRef, priceRef, joiningFee, couponRef, new Dictionary<string, string>(metadata));
        return Task.FromResult(new CardCheckout(id, $"pi_secret_{id}"));
    }

    public Task<string> CreateCouponAsync(
        string accountRef, Guid promoCodeId, string name, int? percentOff, long? amountOff, string currency, string duration, int? durationMonths, CancellationToken cancellationToken)
    {
        Coupons.Add((promoCodeId, percentOff, amountOff, duration, durationMonths));
        return Task.FromResult($"coupon_{promoCodeId:N}");
    }

    public Task<CardCheckout> CreatePaymentIntentAsync(
        string accountRef, string customerRef, long amount, string currency, IReadOnlyDictionary<string, string> metadata, string idempotencyKey,
        CancellationToken cancellationToken)
    {
        var id = $"pi_{idempotencyKey}";
        Intents[id] = (accountRef, amount, new Dictionary<string, string>(metadata));
        return Task.FromResult(new CardCheckout(id, $"pi_secret_{id}"));
    }

    public Task<PaidInvoice> GetInvoiceAsync(string accountRef, string invoiceRef, CancellationToken cancellationToken) => Task.FromResult(Invoices[invoiceRef]);

    public Task<PaidIntent> GetPaymentIntentAsync(string accountRef, string intentRef, CancellationToken cancellationToken) => Task.FromResult(PaidIntents[intentRef]);
}
