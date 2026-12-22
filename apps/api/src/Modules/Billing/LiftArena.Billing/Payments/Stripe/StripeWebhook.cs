using LiftArena.Billing.Persistence;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Observability;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Stripe;

namespace LiftArena.Billing.Payments.Stripe;

/// <summary>
/// POST /api/v1/webhooks/stripe (ADR 0004): checks Stripe's signature, stores the event in the inbox and answers 200 at
/// once; the inbox worker handles it later (and retries). A repeated event ID is stored once. Webhooks are the source of
/// truth for card payments: nothing is ever marked paid because an app said so.
/// </summary>
internal static partial class StripeWebhookEndpoint
{
    public const string Source = "stripe";

    public static void Map(RouteGroupBuilder webhooks) =>
        webhooks.MapPost("/stripe", ReceiveAsync).WithName("StripeWebhook");

    private static async Task<IResult> ReceiveAsync(
        HttpRequest request, BillingDbContext db, IOptions<StripeOptions> options, TimeProvider clock, ILoggerFactory logs, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(request.Body);
        var payload = await reader.ReadToEndAsync(cancellationToken);
        var signature = request.Headers["Stripe-Signature"].ToString();

        Event? stripeEvent = null;
        foreach (var secret in options.Value.WebhookSecrets.Where(s => !string.IsNullOrWhiteSpace(s)))
        {
            try
            {
                // The API version of events follows the account's settings; we read only fields that are stable.
                stripeEvent = EventUtility.ConstructEvent(payload, signature, secret, throwOnApiVersionMismatch: false);
                break;
            }
            catch (StripeException)
            {
                // not signed with this secret: try the next one
            }
        }

        if (stripeEvent is null)
        {
            LogRejected(logs.CreateLogger(typeof(StripeWebhookEndpoint)));
            AppMetrics.WebhookRejected("stripe");
            return TypedResults.BadRequest();
        }

        await db.StoreInboxMessageAsync(Source, stripeEvent.Id, stripeEvent.Type, payload, clock.GetUtcNow(), cancellationToken);
        return TypedResults.Ok();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected a Stripe webhook with a missing or invalid signature.")]
    private static partial void LogRejected(ILogger logger);
}

/// <summary>
/// account.updated (#34): a connected account's capabilities changed. The account's metadata names the gym (set when it
/// was created), so the handler selects that gym first and row-level security applies as in a request.
/// </summary>
internal sealed class AccountUpdatedHandler(TenantContext tenant, BillingDbContext db, TimeProvider clock) : IInboxHandler
{
    public string Source => StripeWebhookEndpoint.Source;

    public bool Handles(string type) => type == EventTypes.AccountUpdated;

    public async Task HandleAsync(InboxMessage message, CancellationToken cancellationToken)
    {
        var stripeEvent = EventUtility.ParseEvent(message.Payload, throwOnApiVersionMismatch: false);
        if (stripeEvent.Data.Object is not Account account
            || !account.Metadata.TryGetValue(StripeMetadata.GymId, out var gymText) || !Guid.TryParse(gymText, out var gymId))
        {
            return; // not one of ours (e.g. an account created by hand in the dashboard)
        }

        tenant.SelectGym(gymId);
        var saved = await db.PaymentAccounts.FirstOrDefaultAsync(a => a.StripeAccountRef == account.Id, cancellationToken);
        if (saved is null)
        {
            return;
        }

        saved.Update(account.ChargesEnabled, account.PayoutsEnabled, account.DetailsSubmitted, clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
    }
}
