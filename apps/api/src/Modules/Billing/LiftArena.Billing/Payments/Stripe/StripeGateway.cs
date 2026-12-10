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
}

/// <summary>Stripe.net calls. Only constructed when a secret key is configured.</summary>
internal sealed class StripeGateway(IOptions<StripeOptions> options) : IStripeGateway
{
    private readonly StripeClient _client = new(options.Value.SecretKey);

    public async Task<string> CreateConnectedAccountAsync(Guid gymId, string gymName, string? email, CancellationToken cancellationToken)
    {
        // Controller properties instead of the deprecated account "type": the gym gets its own full Stripe dashboard,
        // pays Stripe's fees itself, Stripe collects the identity requirements (hosted onboarding) and carries the
        // payment losses. That is what Stripe calls a Standard-like account; LiftArena takes no application fee.
        var account = await new AccountService(_client).CreateAsync(
            new AccountCreateOptions
            {
                Email = email,
                BusinessProfile = new AccountBusinessProfileOptions { Name = gymName },
                Controller = new AccountControllerOptions
                {
                    StripeDashboard = new AccountControllerStripeDashboardOptions { Type = "full" },
                    Fees = new AccountControllerFeesOptions { Payer = "account" },
                    Losses = new AccountControllerLossesOptions { Payments = "stripe" },
                    RequirementCollection = "stripe",
                },
                Metadata = new Dictionary<string, string> { [StripeMetadata.GymId] = gymId.ToString() },
            },
            new RequestOptions { IdempotencyKey = $"connect-account-{gymId}" },
            cancellationToken);
        return account.Id;
    }

    public async Task<Uri> CreateOnboardingLinkAsync(string accountRef, Uri refreshUrl, Uri returnUrl, CancellationToken cancellationToken)
    {
        var link = await new AccountLinkService(_client).CreateAsync(
            new AccountLinkCreateOptions
            {
                Account = accountRef,
                RefreshUrl = refreshUrl.ToString(),
                ReturnUrl = returnUrl.ToString(),
                Type = "account_onboarding",
            },
            cancellationToken: cancellationToken);
        return new Uri(link.Url);
    }

    public async Task<ConnectedAccountState> GetAccountStateAsync(string accountRef, CancellationToken cancellationToken)
    {
        var account = await new AccountService(_client).GetAsync(accountRef, cancellationToken: cancellationToken);
        return new ConnectedAccountState(account.ChargesEnabled, account.PayoutsEnabled, account.DetailsSubmitted);
    }
}

/// <summary>Metadata keys LiftArena puts on Stripe objects, so a webhook event can be traced back to a gym.</summary>
internal static class StripeMetadata
{
    public const string GymId = "gym_id";
}
