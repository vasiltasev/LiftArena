using System.Collections.Concurrent;
using LiftArena.Billing.Payments.Stripe;

namespace LiftArena.IntegrationTests;

/// <summary>
/// Stands in for Stripe in integration tests (no test calls the real API). Records what was created and returns what a test
/// set up for webhooks to read back. Account IDs derive from the gym, so a test can send a matching webhook.
/// </summary>
internal sealed class FakeStripe : IStripeGateway, IPlatformStripeGateway
{
    public List<Guid> AccountsCreated { get; } = [];

    public List<(string Account, Uri RefreshUrl, Uri ReturnUrl)> Links { get; } = [];

    public ConnectedAccountState State { get; set; } = new(false, false, false);

    /// <summary>Set to make the next connected-account creation fail the way Stripe refuses a request.</summary>
    public Exception? RefuseAccounts { get; set; }

    public ConcurrentDictionary<string, (string Account, string Customer, string Price, long JoiningFee, string? Coupon, IReadOnlyDictionary<string, string> Metadata)> Subscriptions { get; } = new();

    public List<(Guid PromoCodeId, int? PercentOff, long? AmountOff, string Duration, int? Months)> Coupons { get; } = [];

    public ConcurrentDictionary<string, (string Account, long Amount, IReadOnlyDictionary<string, string> Metadata)> Intents { get; } = new();

    public ConcurrentDictionary<string, PaidInvoice> Invoices { get; } = new();

    public ConcurrentDictionary<string, PaidIntent> PaidIntents { get; } = new();

    public List<(string Product, long Amount, string? Interval)> Prices { get; } = [];

    public int CustomersCreated { get; private set; }

    public ConcurrentDictionary<string, SubscriptionState> SubscriptionStates { get; } = new();

    /// <summary>Subscription → cancel at period end (true) or undone (false), in call order.</summary>
    public ConcurrentQueue<(string Subscription, bool Cancel)> CancelChanges { get; } = new();

    public ConcurrentQueue<(string Subscription, DateTimeOffset NextCharge)> NextChargeMoves { get; } = new();

    public ConcurrentDictionary<string, (string Customer, IReadOnlyDictionary<string, string> Metadata)> SetupIntents { get; } = new();

    public ConcurrentDictionary<string, SavedCard> SavedCards { get; } = new();

    public ConcurrentQueue<(string Customer, string PaymentMethod, IReadOnlyList<string> Subscriptions)> CardsUsed { get; } = new();

    public ConcurrentQueue<(string? Invoice, string? Intent, long Amount, string IdempotencyKey)> Refunds { get; } = new();

    // LiftArena's own account (#38).
    public ConcurrentQueue<Guid> PlatformCustomers { get; } = new();

    public ConcurrentQueue<(string Product, long Amount, string Interval)> PlatformPrices { get; } = new();

    public ConcurrentQueue<(string Customer, string Price, Guid GymId)> Checkouts { get; } = new();

    public ConcurrentDictionary<string, PlatformSubscriptionState> PlatformSubscriptions { get; } = new();

    public ConcurrentDictionary<string, string> CheckoutSubscriptions { get; } = new();

    public Task<string> CreateConnectedAccountAsync(Guid gymId, string gymName, string? email, CancellationToken cancellationToken)
    {
        if (RefuseAccounts is { } refusal)
        {
            throw refusal;
        }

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

    public Task<SubscriptionState> GetSubscriptionAsync(string accountRef, string subscriptionRef, CancellationToken cancellationToken) =>
        Task.FromResult(SubscriptionStates[subscriptionRef]);

    public Task SetCancelAtPeriodEndAsync(string accountRef, string subscriptionRef, bool cancel, CancellationToken cancellationToken)
    {
        CancelChanges.Enqueue((subscriptionRef, cancel));
        return Task.CompletedTask;
    }

    public Task MoveNextChargeAsync(string accountRef, string subscriptionRef, DateTimeOffset nextChargeAt, CancellationToken cancellationToken)
    {
        NextChargeMoves.Enqueue((subscriptionRef, nextChargeAt));
        return Task.CompletedTask;
    }

    public Task<CardCheckout> CreateSetupIntentAsync(string accountRef, string customerRef, IReadOnlyDictionary<string, string> metadata, CancellationToken cancellationToken)
    {
        var id = $"seti_{SetupIntents.Count + 1}";
        SetupIntents[id] = (customerRef, new Dictionary<string, string>(metadata));
        return Task.FromResult(new CardCheckout(id, $"seti_secret_{id}"));
    }

    public Task<SavedCard> GetSetupIntentAsync(string accountRef, string setupIntentRef, CancellationToken cancellationToken) => Task.FromResult(SavedCards[setupIntentRef]);

    public Task UseCardAsync(string accountRef, string customerRef, string paymentMethodRef, IReadOnlyList<string> subscriptionRefs, CancellationToken cancellationToken)
    {
        CardsUsed.Enqueue((customerRef, paymentMethodRef, subscriptionRefs));
        return Task.CompletedTask;
    }

    /// <summary>Customers with a saved card (#204); a customer in <see cref="DecliningCustomers"/> gets a refused charge.</summary>
    public ConcurrentDictionary<string, bool> CustomersWithCards { get; } = new();

    public ConcurrentDictionary<string, bool> DecliningCustomers { get; } = new();

    /// <summary>Off-session charges by idempotency key (Stripe answers the same key with the same charge).</summary>
    public ConcurrentDictionary<string, (string Customer, long Amount, IReadOnlyDictionary<string, string> Metadata)> OffSessionCharges { get; } = new();

    public Task<OffSessionCharge?> ChargeSavedCardAsync(
        string accountRef, string customerRef, long amount, string currency, string description, IReadOnlyDictionary<string, string> metadata, string idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (!CustomersWithCards.ContainsKey(customerRef))
        {
            return Task.FromResult<OffSessionCharge?>(null);
        }

        if (DecliningCustomers.ContainsKey(customerRef))
        {
            return Task.FromResult<OffSessionCharge?>(new OffSessionCharge(false, $"pi_declined_{idempotencyKey}"));
        }

        OffSessionCharges.TryAdd(idempotencyKey, (customerRef, amount, new Dictionary<string, string>(metadata)));
        return Task.FromResult<OffSessionCharge?>(new OffSessionCharge(true, $"pi_{idempotencyKey}"));
    }

    public Task<string> RefundAsync(string accountRef, string? invoiceRef, string? intentRef, long amount, string idempotencyKey, CancellationToken cancellationToken)
    {
        Refunds.Enqueue((invoiceRef, intentRef, amount, idempotencyKey));
        return Task.FromResult($"re_{Refunds.Count}");
    }

    Task<string> IPlatformStripeGateway.CreateCustomerAsync(Guid gymId, string gymName, string? email, CancellationToken cancellationToken)
    {
        PlatformCustomers.Enqueue(gymId);
        return Task.FromResult($"cus_platform_{gymId:N}");
    }

    Task<string> IPlatformStripeGateway.CreateProductAsync(string planCode, string name, CancellationToken cancellationToken) => Task.FromResult($"prod_platform_{planCode}");

    Task<string> IPlatformStripeGateway.CreatePriceAsync(string productRef, long amount, string currency, string interval, CancellationToken cancellationToken)
    {
        PlatformPrices.Enqueue((productRef, amount, interval));
        return Task.FromResult($"price_platform_{productRef}_{interval}");
    }

    public Task<Uri> CreateCheckoutAsync(string customerRef, string priceRef, Guid gymId, Uri successUrl, Uri cancelUrl, CancellationToken cancellationToken)
    {
        Checkouts.Enqueue((customerRef, priceRef, gymId));
        return Task.FromResult(new Uri($"https://checkout.stripe.test/{gymId:N}/{Checkouts.Count}"));
    }

    public Task<Uri> CreatePortalAsync(string customerRef, Uri returnUrl, CancellationToken cancellationToken) =>
        Task.FromResult(new Uri($"https://billing.stripe.test/{customerRef}"));

    Task<PlatformSubscriptionState> IPlatformStripeGateway.GetSubscriptionAsync(string subscriptionRef, CancellationToken cancellationToken) =>
        Task.FromResult(PlatformSubscriptions[subscriptionRef]);

    public Task<string?> GetCheckoutSubscriptionAsync(string sessionRef, CancellationToken cancellationToken) =>
        Task.FromResult(CheckoutSubscriptions.TryGetValue(sessionRef, out var subscription) ? subscription : null);
}
