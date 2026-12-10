using LiftArena.Billing.Domain;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Stripe;

namespace LiftArena.Billing.Payments.Stripe;

/// <summary>
/// Stripe refused a request (or couldn't be reached): the app gets a translatable 502 "billing.stripe_error" instead of
/// a bare 500, and the log keeps Stripe's own message and request ID for us. Runs inside the host's exception handler
/// middleware (IExceptionHandler, .NET 8+); other exceptions fall through to the normal 500.
/// </summary>
internal sealed partial class StripeExceptionHandler(ILogger<StripeExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not StripeException stripe)
        {
            return false;
        }

        LogStripeError(logger, stripe.StripeError?.Type, stripe.StripeError?.Code, stripe.StripeError?.RequestLogUrl, stripe.Message);
        await BillingErrors.StripeError.ToProblem(StatusCodes.Status502BadGateway).ExecuteAsync(httpContext);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Stripe refused a request ({Type}, {Code}, {RequestLog}): {Message}")]
    private static partial void LogStripeError(ILogger logger, string? type, string? code, string? requestLog, string message);
}
