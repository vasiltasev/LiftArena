using LiftArena.Billing.Domain;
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

/// <param name="StripeConfigured">False on a server without Stripe keys: only cash and bank transfer work.</param>
internal sealed record PaymentAccountResponse(
    PaymentAccountStatus Status, bool ChargesEnabled, bool PayoutsEnabled, bool DetailsSubmitted, DateTimeOffset? OnboardingCompletedAt, bool StripeConfigured);

internal sealed record OnboardingLinkResponse(Uri Url);

/// <summary>Where Stripe's onboarding sends the owner back to (the web app): Auth:WebBaseUrl, shared with Identity.</summary>
internal sealed class BillingWebOptions
{
    public Uri WebBaseUrl { get; set; } = new("http://localhost:5173");
}

/// <summary>
/// Stripe Connect onboarding (#34): the Owner connects the gym's own Stripe account, so members' card payments go
/// straight to the gym (direct charges). The first call creates the connected account; every call returns a fresh
/// link to Stripe's hosted onboarding (links are single-use and short-lived), which sends the owner back to Settings →
/// Payments. The status comes from Stripe: the webhook keeps it current, and ?refresh=true asks Stripe right away.
/// </summary>
internal static class PaymentAccountEndpoints
{
    public static readonly Error StripeNotConfigured =
        Error.Conflict("billing.stripe_not_configured", "Card payments aren't set up on this server.");

    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/payments/account", GetAsync).WithName("GetPaymentAccount").WithTags("Payments")
            .WithSummary("The gym's Stripe account status (?refresh=true asks Stripe now)").RequirePermission(Permissions.BillingManage);

        gym.MapPost("/payments/connect", ConnectAsync).WithName("ConnectPaymentAccount").RefuseInDemo().WithTags("Payments")
            .WithSummary("Create the gym's Stripe account if needed and return a link to Stripe's onboarding").RequirePermission(Permissions.BillingManage)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<Ok<PaymentAccountResponse>> GetAsync(
        bool? refresh, BillingDbContext db, IServiceProvider services, IOptions<StripeOptions> stripe, TimeProvider clock, CancellationToken cancellationToken)
    {
        var account = await db.PaymentAccounts.FirstOrDefaultAsync(cancellationToken);
        if (account is not null && refresh == true && stripe.Value.IsConfigured)
        {
            var state = await services.GetRequiredService<IStripeGateway>().GetAccountStateAsync(account.StripeAccountRef, cancellationToken);
            account.Update(state.ChargesEnabled, state.PayoutsEnabled, state.DetailsSubmitted, clock.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
        }

        return TypedResults.Ok(Response(account, stripe.Value.IsConfigured));
    }

    private static async Task<Results<Ok<OnboardingLinkResponse>, ProblemHttpResult>> ConnectAsync(
        ITenantContext tenant, ITenancyApi tenancy, BillingDbContext db, IServiceProvider services, IOptions<StripeOptions> stripe,
        IOptions<BillingWebOptions> web, CancellationToken cancellationToken)
    {
        if (!stripe.Value.IsConfigured)
        {
            return StripeNotConfigured.ToProblem();
        }

        var gateway = services.GetRequiredService<IStripeGateway>();
        var gymId = tenant.GymId!.Value;
        var account = await db.PaymentAccounts.FirstOrDefaultAsync(cancellationToken);
        if (account is null)
        {
            var gym = await tenancy.GetGymByIdAsync(gymId, cancellationToken);
            var accountRef = await gateway.CreateConnectedAccountAsync(gymId, gym!.Name, null, cancellationToken);
            account = GymPaymentAccount.Connect(gymId, accountRef);
            db.PaymentAccounts.Add(account);
            await db.SaveChangesAsync(cancellationToken);
        }

        var settings = new Uri(web.Value.WebBaseUrl, "/dashboard/settings/payments");
        var link = await gateway.CreateOnboardingLinkAsync(
            account.StripeAccountRef, new Uri($"{settings}?stripe=refresh"), new Uri($"{settings}?stripe=return"), cancellationToken);
        return TypedResults.Ok(new OnboardingLinkResponse(link));
    }

    private static PaymentAccountResponse Response(GymPaymentAccount? a, bool configured) => a is null
        ? new(PaymentAccountStatus.NotConnected, false, false, false, null, configured)
        : new(a.Status, a.ChargesEnabled, a.PayoutsEnabled, a.DetailsSubmitted, a.OnboardingCompletedAt, configured);
}
