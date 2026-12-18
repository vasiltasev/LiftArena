using Microsoft.Extensions.Options;
using Stripe;

namespace LiftArena.Billing.Payments.Stripe;

/// <summary>
/// Stripe settings (test keys locally, Key Vault in Azure). Everything is optional: without a secret key the app still
/// runs (cash and bank transfer work); card features answer billing.stripe_not_configured.
/// </summary>
internal sealed class StripeOptions
{
    public const string Section = "Stripe";

    public string? SecretKey { get; set; }

    public string? PublishableKey { get; set; }

    /// <summary>
    /// Signing secrets of the webhook endpoints: Stripe gives the platform endpoint and the Connect endpoint different
    /// secrets (the Stripe CLI uses one for both). An event is accepted if it is signed with any of them.
    /// </summary>
    public IReadOnlyList<string> WebhookSecrets { get; set; } = [];

    public bool IsConfigured => !string.IsNullOrWhiteSpace(SecretKey);
}

internal sealed record ConnectedAccountState(bool ChargesEnabled, bool PayoutsEnabled, bool DetailsSubmitted);

/// <summary>What the Payment Sheet needs: the client secret of the payment to confirm on the phone.</summary>
internal sealed record CardCheckout(string ObjectRef, string ClientSecret);

/// <summary>A paid invoice of a subscription, as Stripe reports it (amounts in minor units, period of the subscription line).</summary>
internal sealed record PaidInvoice(
    string InvoiceRef, string? SubscriptionRef, bool IsPaid, long AmountPaid, string Currency, DateTimeOffset? PeriodStart, DateTimeOffset? PeriodEnd,
    IReadOnlyDictionary<string, string> Metadata);

internal sealed record PaidIntent(string IntentRef, bool Succeeded, long Amount, string Currency, IReadOnlyDictionary<string, string> Metadata);

/// <summary>A subscription as Stripe reports it (status "canceled" once it has ended).</summary>
internal sealed record SubscriptionState(string SubscriptionRef, string Status, IReadOnlyDictionary<string, string> Metadata);

/// <summary>A card saved through a SetupIntent (update card, #36).</summary>
/// <param name="IntentRef">The payment intent (also kept for a refused attempt, for the gym's Stripe dashboard).</param>
internal sealed record OffSessionCharge(bool Charged, string IntentRef);

internal sealed record SavedCard(string SetupIntentRef, bool Succeeded, string? CustomerRef, string? PaymentMethodRef, IReadOnlyDictionary<string, string> Metadata);

/// <summary>
/// The calls Billing makes to Stripe, behind our own interface (ports and adapters, ADR 0005): handlers and tests don't
/// depend on Stripe's SDK, and integration tests use a fake instead of the network.
/// </summary>
internal interface IStripeGateway
{
    /// <summary>A connected account for the gym (direct charges, ADR 0005); the gym ID goes into its metadata.</summary>
    Task<string> CreateConnectedAccountAsync(Guid gymId, string gymName, string? email, CancellationToken cancellationToken);

    /// <summary>A one-time link to Stripe's hosted onboarding (expires after a few minutes, used once).</summary>
    Task<Uri> CreateOnboardingLinkAsync(string accountRef, Uri refreshUrl, Uri returnUrl, CancellationToken cancellationToken);

    Task<ConnectedAccountState> GetAccountStateAsync(string accountRef, CancellationToken cancellationToken);

    // Everything below runs on the gym's connected account (direct charges).
    Task<string> CreateCustomerAsync(string accountRef, Guid gymId, Guid gymUserId, string name, string email, CancellationToken cancellationToken);

    Task<string> CreateProductAsync(string accountRef, Guid gymId, Guid planId, string name, CancellationToken cancellationToken);

    /// <summary>A price for the product: recurring (month / year) when <paramref name="interval"/> is set, else one-time.</summary>
    Task<string> CreatePriceAsync(string accountRef, string productRef, long amount, string currency, string? interval, CancellationToken cancellationToken);

    /// <summary>
    /// A subscription waiting for its first payment (default_incomplete): the Payment Sheet confirms the first invoice. A
    /// joining fee is added to that first invoice only.
    /// </summary>
    Task<CardCheckout> CreateSubscriptionAsync(
        string accountRef, string customerRef, string priceRef, long joiningFee, string currency, string? couponRef, IReadOnlyDictionary<string, string> metadata,
        string idempotencyKey, CancellationToken cancellationToken);

    /// <summary>A coupon on the gym's account for a promo code: percent or amount off, once / for N months / forever.</summary>
    Task<string> CreateCouponAsync(
        string accountRef, Guid promoCodeId, string name, int? percentOff, long? amountOff, string currency, string duration, int? durationMonths, CancellationToken cancellationToken);

    Task<CardCheckout> CreatePaymentIntentAsync(
        string accountRef, string customerRef, long amount, string currency, IReadOnlyDictionary<string, string> metadata, string idempotencyKey,
        CancellationToken cancellationToken);

    /// <summary>Read back from Stripe with this SDK's API version, so handlers never depend on a webhook's payload shape.</summary>
    Task<PaidInvoice> GetInvoiceAsync(string accountRef, string invoiceRef, CancellationToken cancellationToken);

    Task<PaidIntent> GetPaymentIntentAsync(string accountRef, string intentRef, CancellationToken cancellationToken);

    Task<SubscriptionState> GetSubscriptionAsync(string accountRef, string subscriptionRef, CancellationToken cancellationToken);

    /// <summary>Cancel at the end of the paid period, or undo that (#36).</summary>
    Task SetCancelAtPeriodEndAsync(string accountRef, string subscriptionRef, bool cancel, CancellationToken cancellationToken);

    /// <summary>
    /// Moves the next charge to <paramref name="nextChargeAt"/> without charging or crediting anything (a freeze, #36): Stripe
    /// treats the time until then as a trial, and billing continues from that date.
    /// </summary>
    Task MoveNextChargeAsync(string accountRef, string subscriptionRef, DateTimeOffset nextChargeAt, CancellationToken cancellationToken);

    /// <summary>A SetupIntent to save a new card for off-session charges (the Payment Sheet in setup mode).</summary>
    Task<CardCheckout> CreateSetupIntentAsync(string accountRef, string customerRef, IReadOnlyDictionary<string, string> metadata, CancellationToken cancellationToken);

    Task<SavedCard> GetSetupIntentAsync(string accountRef, string setupIntentRef, CancellationToken cancellationToken);

    /// <summary>
    /// Makes the saved card the default for the customer and these subscriptions, and retries the open invoice of any
    /// subscription that is past due (a declined retry is left to Stripe's own retries).
    /// </summary>
    Task UseCardAsync(string accountRef, string customerRef, string paymentMethodRef, IReadOnlyList<string> subscriptionRefs, CancellationToken cancellationToken);

    /// <summary>
    /// Charges the customer's saved card without them confirming it (a desk sale, #204): the default card, else the newest
    /// saved card. Null when the customer has no card; a declined card (or one needing 3-D Secure) gives a result that isn't
    /// <see cref="OffSessionCharge.Charged"/>.
    /// </summary>
    Task<OffSessionCharge?> ChargeSavedCardAsync(
        string accountRef, string customerRef, long amount, string currency, string description, IReadOnlyDictionary<string, string> metadata, string idempotencyKey,
        CancellationToken cancellationToken);

        /// <summary>Refunds part or all of a card payment (an invoice's payment or a one-time payment intent); returns Stripe's refund.</summary>
    Task<string> RefundAsync(string accountRef, string? invoiceRef, string? intentRef, long amount, string idempotencyKey, CancellationToken cancellationToken);
}

/// <summary>Stripe.net calls. Only constructed when a secret key is configured.</summary>
internal sealed class StripeGateway(IOptions<StripeOptions> options) : IStripeGateway
{
    private readonly StripeClient _client = new(options.Value.SecretKey);

    public async Task<string> CreateConnectedAccountAsync(Guid gymId, string gymName, string? email, CancellationToken cancellationToken)
    {
        // Accounts v2 (Stripe refuses v1 account creation for new Connect platforms). Same arrangement as before: the gym
        // gets its own full Stripe dashboard, pays Stripe's fees itself, Stripe carries payment losses and collects the
        // identity requirements in its hosted onboarding. LiftArena takes no application fee. The country is the
        // platform's own (in test mode a gym in North Macedonia can't have a Stripe account of its own country).
        var platform = await new AccountService(_client).GetSelfAsync(cancellationToken: cancellationToken);
        var account = await _client.V2.Core.Accounts.CreateAsync(
            new global::Stripe.V2.Core.AccountCreateOptions
            {
                DisplayName = gymName,
                ContactEmail = email,
                Dashboard = "full",
                Identity = new global::Stripe.V2.Core.AccountCreateIdentityOptions { Country = platform.Country?.ToLowerInvariant() },
                Defaults = new global::Stripe.V2.Core.AccountCreateDefaultsOptions
                {
                    Responsibilities = new global::Stripe.V2.Core.AccountCreateDefaultsResponsibilitiesOptions { FeesCollector = "stripe", LossesCollector = "stripe" },
                },
                Configuration = new global::Stripe.V2.Core.AccountCreateConfigurationOptions
                {
                    Merchant = new global::Stripe.V2.Core.AccountCreateConfigurationMerchantOptions
                    {
                        Capabilities = new global::Stripe.V2.Core.AccountCreateConfigurationMerchantCapabilitiesOptions
                        {
                            CardPayments = new global::Stripe.V2.Core.AccountCreateConfigurationMerchantCapabilitiesCardPaymentsOptions { Requested = true },
                        },
                    },
                },
                Metadata = new Dictionary<string, string> { [StripeMetadata.GymId] = gymId.ToString() },
            },
            new RequestOptions { IdempotencyKey = $"connect-account-v2-{gymId}" },
            cancellationToken);
        return account.Id;
    }

    public async Task<Uri> CreateOnboardingLinkAsync(string accountRef, Uri refreshUrl, Uri returnUrl, CancellationToken cancellationToken)
    {
        var link = await _client.V2.Core.AccountLinks.CreateAsync(
            new global::Stripe.V2.Core.AccountLinkCreateOptions
            {
                Account = accountRef,
                UseCase = new global::Stripe.V2.Core.AccountLinkCreateUseCaseOptions
                {
                    Type = "account_onboarding",
                    AccountOnboarding = new global::Stripe.V2.Core.AccountLinkCreateUseCaseAccountOnboardingOptions
                    {
                        RefreshUrl = refreshUrl.ToString(),
                        ReturnUrl = returnUrl.ToString(),
                    },
                },
            },
            cancellationToken: cancellationToken);
        return new Uri(link.Url);
    }

    public async Task<ConnectedAccountState> GetAccountStateAsync(string accountRef, CancellationToken cancellationToken)
    {
        var account = await _client.V2.Core.Accounts.GetAsync(
            accountRef,
            new global::Stripe.V2.Core.AccountGetOptions { Include = ["configuration.merchant", "requirements"] },
            cancellationToken: cancellationToken);
        var capabilities = account.Configuration?.Merchant?.Capabilities;
        var charges = capabilities?.CardPayments?.Status == "active";
        var payouts = capabilities?.StripeBalance?.Payouts?.Status == "active";

        // "Details submitted": nothing left that the gym itself has to provide (Stripe may still be reviewing).
        var waitingForGym = account.Requirements?.Entries?.Any(e => e.AwaitingActionFrom == "user") ?? true;
        return new ConnectedAccountState(charges, payouts, charges || !waitingForGym);
    }

    public async Task<string> CreateCustomerAsync(string accountRef, Guid gymId, Guid gymUserId, string name, string email, CancellationToken cancellationToken)
    {
        var customer = await new CustomerService(_client).CreateAsync(
            new CustomerCreateOptions
            {
                Name = name,
                Email = email,
                Metadata = new Dictionary<string, string> { [StripeMetadata.GymId] = gymId.ToString(), [StripeMetadata.GymUserId] = gymUserId.ToString() },
            },
            On(accountRef, $"customer-{gymUserId}"),
            cancellationToken);
        return customer.Id;
    }

    public async Task<string> CreateProductAsync(string accountRef, Guid gymId, Guid planId, string name, CancellationToken cancellationToken)
    {
        var product = await new ProductService(_client).CreateAsync(
            new ProductCreateOptions { Name = name, Metadata = new Dictionary<string, string> { [StripeMetadata.GymId] = gymId.ToString(), [StripeMetadata.PlanId] = planId.ToString() } },
            On(accountRef, $"product-{planId}"),
            cancellationToken);
        return product.Id;
    }

    public async Task<string> CreatePriceAsync(string accountRef, string productRef, long amount, string currency, string? interval, CancellationToken cancellationToken)
    {
        var price = await new PriceService(_client).CreateAsync(
            new PriceCreateOptions
            {
                Product = productRef,
                UnitAmount = amount,
                Currency = currency.ToLowerInvariant(),
                Recurring = interval is null ? null : new PriceRecurringOptions { Interval = interval },
            },
            On(accountRef, $"price-{productRef}-{amount}-{currency}-{interval ?? "once"}"),
            cancellationToken);
        return price.Id;
    }

    public async Task<CardCheckout> CreateSubscriptionAsync(
        string accountRef, string customerRef, string priceRef, long joiningFee, string currency, string? couponRef, IReadOnlyDictionary<string, string> metadata,
        string idempotencyKey, CancellationToken cancellationToken)
    {
        var options = new SubscriptionCreateOptions
        {
            Customer = customerRef,
            // The discount sits on the offer's item only, so the joining fee (a separate one-off item) is never discounted.
            Items = [new SubscriptionItemOptions { Price = priceRef, Discounts = couponRef is null ? null : [new SubscriptionItemDiscountOptions { Coupon = couponRef }] }],
            PaymentBehavior = "default_incomplete", // the Payment Sheet confirms the first invoice
            PaymentSettings = new SubscriptionPaymentSettingsOptions { SaveDefaultPaymentMethod = "on_subscription" },
            Metadata = new Dictionary<string, string>(metadata),
            Expand = ["latest_invoice.confirmation_secret"],
        };
        if (joiningFee > 0)
        {
            options.AddInvoiceItems = [new SubscriptionAddInvoiceItemOptions { PriceData = new SubscriptionAddInvoiceItemPriceDataOptions { Currency = currency.ToLowerInvariant(), UnitAmount = joiningFee, Product = await JoiningFeeProductAsync(accountRef, cancellationToken) } }];
        }

        var subscription = await new SubscriptionService(_client).CreateAsync(options, On(accountRef, idempotencyKey), cancellationToken);
        return new CardCheckout(subscription.Id, subscription.LatestInvoice.ConfirmationSecret.ClientSecret);
    }

    public async Task<string> CreateCouponAsync(
        string accountRef, Guid promoCodeId, string name, int? percentOff, long? amountOff, string currency, string duration, int? durationMonths, CancellationToken cancellationToken)
    {
        var coupon = await new CouponService(_client).CreateAsync(
            new CouponCreateOptions
            {
                Name = name,
                PercentOff = percentOff,
                AmountOff = percentOff is null ? amountOff : null,
                Currency = percentOff is null ? currency.ToLowerInvariant() : null,
                Duration = duration,
                DurationInMonths = durationMonths,
            },
            On(accountRef, $"coupon-{promoCodeId}"),
            cancellationToken);
        return coupon.Id;
    }

    public async Task<CardCheckout> CreatePaymentIntentAsync(
        string accountRef, string customerRef, long amount, string currency, IReadOnlyDictionary<string, string> metadata, string idempotencyKey,
        CancellationToken cancellationToken)
    {
        var intent = await new PaymentIntentService(_client).CreateAsync(
            new PaymentIntentCreateOptions
            {
                Customer = customerRef,
                Amount = amount,
                Currency = currency.ToLowerInvariant(),
                AutomaticPaymentMethods = new PaymentIntentAutomaticPaymentMethodsOptions { Enabled = true },
                Metadata = new Dictionary<string, string>(metadata),
            },
            On(accountRef, idempotencyKey),
            cancellationToken);
        return new CardCheckout(intent.Id, intent.ClientSecret);
    }

    public async Task<PaidInvoice> GetInvoiceAsync(string accountRef, string invoiceRef, CancellationToken cancellationToken)
    {
        var invoice = await new InvoiceService(_client).GetAsync(invoiceRef, null, On(accountRef), cancellationToken);
        var details = invoice.Parent?.SubscriptionDetails;
        var line = invoice.Lines?.Data?.FirstOrDefault(l => l.Parent?.SubscriptionItemDetails is not null) ?? invoice.Lines?.Data?.FirstOrDefault();
        return new PaidInvoice(
            invoice.Id, details?.SubscriptionId, invoice.Status == "paid", invoice.AmountPaid, invoice.Currency.ToUpperInvariant(),
            line?.Period?.Start is { } start ? new DateTimeOffset(start, TimeSpan.Zero) : null,
            line?.Period?.End is { } end ? new DateTimeOffset(end, TimeSpan.Zero) : null,
            details?.Metadata ?? new Dictionary<string, string>());
    }

    public async Task<PaidIntent> GetPaymentIntentAsync(string accountRef, string intentRef, CancellationToken cancellationToken)
    {
        var intent = await new PaymentIntentService(_client).GetAsync(intentRef, null, On(accountRef), cancellationToken);
        return new PaidIntent(intent.Id, intent.Status == "succeeded", intent.Amount, intent.Currency.ToUpperInvariant(), intent.Metadata ?? new Dictionary<string, string>());
    }

    public async Task<SubscriptionState> GetSubscriptionAsync(string accountRef, string subscriptionRef, CancellationToken cancellationToken)
    {
        var subscription = await new SubscriptionService(_client).GetAsync(subscriptionRef, null, On(accountRef), cancellationToken);
        return new SubscriptionState(subscription.Id, subscription.Status, subscription.Metadata ?? new Dictionary<string, string>());
    }

    public Task SetCancelAtPeriodEndAsync(string accountRef, string subscriptionRef, bool cancel, CancellationToken cancellationToken) =>
        new SubscriptionService(_client).UpdateAsync(subscriptionRef, new SubscriptionUpdateOptions { CancelAtPeriodEnd = cancel }, On(accountRef), cancellationToken);

    public Task MoveNextChargeAsync(string accountRef, string subscriptionRef, DateTimeOffset nextChargeAt, CancellationToken cancellationToken) =>
        // The "trial_end trick": a trial until the new date, no proration, so nothing is charged or credited now and the
        // billing cycle restarts on that date. Pausing collection instead would keep the old dates and skip invoices.
        new SubscriptionService(_client).UpdateAsync(
            subscriptionRef,
            new SubscriptionUpdateOptions { TrialEnd = nextChargeAt.UtcDateTime, ProrationBehavior = "none" },
            On(accountRef),
            cancellationToken);

    public async Task<CardCheckout> CreateSetupIntentAsync(string accountRef, string customerRef, IReadOnlyDictionary<string, string> metadata, CancellationToken cancellationToken)
    {
        var intent = await new SetupIntentService(_client).CreateAsync(
            new SetupIntentCreateOptions
            {
                Customer = customerRef,
                Usage = "off_session",
                AutomaticPaymentMethods = new SetupIntentAutomaticPaymentMethodsOptions { Enabled = true },
                Metadata = new Dictionary<string, string>(metadata),
            },
            On(accountRef),
            cancellationToken);
        return new CardCheckout(intent.Id, intent.ClientSecret);
    }

    public async Task<SavedCard> GetSetupIntentAsync(string accountRef, string setupIntentRef, CancellationToken cancellationToken)
    {
        var intent = await new SetupIntentService(_client).GetAsync(setupIntentRef, null, On(accountRef), cancellationToken);
        return new SavedCard(intent.Id, intent.Status == "succeeded", intent.CustomerId, intent.PaymentMethodId, intent.Metadata ?? new Dictionary<string, string>());
    }

    public async Task UseCardAsync(string accountRef, string customerRef, string paymentMethodRef, IReadOnlyList<string> subscriptionRefs, CancellationToken cancellationToken)
    {
        await new CustomerService(_client).UpdateAsync(
            customerRef,
            new CustomerUpdateOptions { InvoiceSettings = new CustomerInvoiceSettingsOptions { DefaultPaymentMethod = paymentMethodRef } },
            On(accountRef),
            cancellationToken);
        var subscriptions = new SubscriptionService(_client);
        foreach (var subscriptionRef in subscriptionRefs)
        {
            // Subscriptions keep their own default card (save_default_payment_method), which wins over the customer's.
            var subscription = await subscriptions.UpdateAsync(
                subscriptionRef, new SubscriptionUpdateOptions { DefaultPaymentMethod = paymentMethodRef }, On(accountRef), cancellationToken);
            if (subscription.Status == "past_due" && subscription.LatestInvoiceId is { } invoiceRef)
            {
                try
                {
                    await new InvoiceService(_client).PayAsync(invoiceRef, new InvoicePayOptions { PaymentMethod = paymentMethodRef }, On(accountRef), cancellationToken);
                }
                catch (StripeException ex) when (ex.StripeError?.Type == "card_error")
                {
                    // Declined again: Stripe keeps retrying and sends invoice.payment_failed.
                }
            }
        }
    }

    public async Task<OffSessionCharge?> ChargeSavedCardAsync(
        string accountRef, string customerRef, long amount, string currency, string description, IReadOnlyDictionary<string, string> metadata, string idempotencyKey,
        CancellationToken cancellationToken)
    {
        var customer = await new CustomerService(_client).GetAsync(customerRef, null, On(accountRef), cancellationToken);
        var card = customer.InvoiceSettings?.DefaultPaymentMethodId;
        if (card is null)
        {
            var cards = await new PaymentMethodService(_client).ListAsync(
                new PaymentMethodListOptions { Customer = customerRef, Type = "card", Limit = 1 }, On(accountRef), cancellationToken);
            card = cards.Data.FirstOrDefault()?.Id;
        }

        if (card is null)
        {
            return null;
        }

        try
        {
            var intent = await new PaymentIntentService(_client).CreateAsync(
                new PaymentIntentCreateOptions
                {
                    Customer = customerRef,
                    PaymentMethod = card,
                    Amount = amount,
                    Currency = currency.ToLowerInvariant(),
                    Description = description,
                    OffSession = true,
                    Confirm = true,
                    Metadata = new Dictionary<string, string>(metadata),
                },
                On(accountRef, idempotencyKey),
                cancellationToken);
            return new OffSessionCharge(intent.Status == "succeeded", intent.Id);
        }
        catch (StripeException ex) when (ex.StripeError?.Type == "card_error")
        {
            // Declined, or authentication_required (the member would have to confirm in their bank's app).
            return new OffSessionCharge(false, ex.StripeError.PaymentIntent?.Id ?? "");
        }
    }

        public async Task<string> RefundAsync(string accountRef, string? invoiceRef, string? intentRef, long amount, string idempotencyKey, CancellationToken cancellationToken)
    {
        if (intentRef is null && invoiceRef is not null)
        {
            // An invoice is paid through a payment intent listed in its payments.
            var payments = await new InvoicePaymentService(_client).ListAsync(new InvoicePaymentListOptions { Invoice = invoiceRef }, On(accountRef), cancellationToken);
            intentRef = payments.Data.FirstOrDefault(p => p.Status == "paid")?.Payment?.PaymentIntentId;
        }

        var refund = await new RefundService(_client).CreateAsync(
            new RefundCreateOptions { PaymentIntent = intentRef ?? throw new InvalidOperationException($"No payment intent for invoice {invoiceRef}."), Amount = amount },
            On(accountRef, idempotencyKey),
            cancellationToken);
        return refund.Id;
    }

    /// <summary>One "Joining fee" product per connected account (the idempotency key makes repeated calls return the same one).</summary>
    private async Task<string> JoiningFeeProductAsync(string accountRef, CancellationToken cancellationToken) =>
        (await new ProductService(_client).CreateAsync(new ProductCreateOptions { Name = "Joining fee" }, On(accountRef, $"joining-fee-product-{accountRef}"), cancellationToken)).Id;

    /// <summary>A call made on the gym's connected account (Stripe-Account header), optionally idempotent.</summary>
    private static RequestOptions On(string accountRef, string? idempotencyKey = null) => new() { StripeAccount = accountRef, IdempotencyKey = idempotencyKey };
}

/// <summary>Metadata keys LiftArena puts on Stripe objects, so a webhook event can be traced back to a gym.</summary>
internal static class StripeMetadata
{
    public const string GymId = "gym_id";
    public const string GymUserId = "gym_user_id";
    public const string PlanId = "plan_id";
    public const string MemberPlanId = "member_plan_id";

    /// <summary>"one_time" on a payment intent that pays a whole purchase (subscription invoices' intents don't have it).</summary>
    public const string Purchase = "purchase";
}
