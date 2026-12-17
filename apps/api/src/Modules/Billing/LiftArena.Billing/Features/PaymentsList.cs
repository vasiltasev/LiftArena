using FluentValidation;
using LiftArena.Billing.Domain;
using LiftArena.Billing.Payments.Stripe;
using LiftArena.Billing.Persistence;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using LiftArena.SharedKernel.Domain;

namespace LiftArena.Billing.Features;

/// <param name="MemberName">Whose payment ("" if the person deleted their account: the payment stays, anonymized).</param>
/// <param name="RecordedByName">Who took a cash / bank transfer payment.</param>
internal sealed record PaymentListItem(PaymentResponse Payment, string MemberName, string? RecordedByName);

internal sealed record PaymentPage(IReadOnlyList<PaymentListItem> Items, int Page, int PageSize, int TotalCount);

/// <param name="Amount">Empty = everything not refunded yet.</param>
internal sealed record RefundPaymentRequest(Money? Amount, string? Reason);

internal sealed class RefundPaymentValidator : AbstractValidator<RefundPaymentRequest>
{
    public RefundPaymentValidator()
    {
        RuleFor(r => r.Amount!.Value.Amount).GreaterThan(0).WithErrorCode(BillingErrors.RefundAmountInvalid).OverridePropertyName("amount").When(r => r.Amount is not null);
        RuleFor(r => r.Reason).MaximumLength(500).WithErrorCode(BillingErrors.ReasonTooLong);
    }
}

/// <summary>Payments for the desk (#33): newest first, by member and date range, in pages. Names come from Tenancy + Identity.</summary>
internal static class PaymentsListEndpoint
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/payments", ListAsync).WithName("GetPayments").WithTags("Memberships")
            .WithSummary("Payments, newest first: ?gymUserId=&from=&to=&page=&pageSize=").RequirePermission(Permissions.PaymentsRecord);

        gym.MapPost("/payments/{id:guid}/refund", RefundAsync).WithName("RefundPayment").WithTags("Memberships")
            .WithSummary("Refund all or part of a payment: through Stripe for cards, recorded for cash (Owner, Manager; Idempotency-Key required)")
            .RequirePermission(Permissions.PaymentsRefund).WithValidation<RefundPaymentRequest>().WithIdempotency<BillingDbContext>()
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
    }

    /// <summary>
    /// A refund (#36). The payment row is locked until commit, so two refunds at once can't give back more than was paid.
    /// The Stripe idempotency key is made from the payment and what was refunded before: if saving fails after Stripe
    /// refunded, a retry sends the same key and Stripe returns the same refund instead of paying out twice. The plan keeps
    /// running: cancelling is a separate decision.
    /// </summary>
    private static async Task<Results<Ok<PaymentResponse>, ValidationProblem, ProblemHttpResult>> RefundAsync(
        Guid id, RefundPaymentRequest request, ITenantContext tenant, BillingDbContext db, IServiceProvider services, TimeProvider clock,
        IAuditLog audit, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM billing.payments WHERE id = {id} FOR UPDATE", cancellationToken);
        if (await db.Payments.FirstOrDefaultAsync(p => p.Id == id, cancellationToken) is not { } payment)
        {
            return BillingErrors.PaymentNotFound.ToProblem();
        }

        if (!payment.CanRefund)
        {
            return BillingErrors.CantRefund.ToProblem();
        }

        var amount = request.Amount ?? payment.Refundable;
        if (amount.Currency != payment.Amount.Currency || amount.Amount > payment.Refundable.Amount)
        {
            return ValidationProblems.Field("amount", BillingErrors.RefundAmountInvalid);
        }

        string? refundRef = null;
        if (payment.Method is PaymentMethod.Card or PaymentMethod.CardOnFile)
        {
            var account = await db.PaymentAccounts.SingleAsync(cancellationToken);
            refundRef = await services.GetRequiredService<IStripeGateway>().RefundAsync(
                account.StripeAccountRef, payment.StripeInvoiceRef, payment.StripePaymentIntentRef, amount.Amount,
                $"refund-{payment.Id}-{payment.RefundedAmount.Amount}-{amount.Amount}", cancellationToken);
        }

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        var refundedBefore = payment.RefundedAmount;
        payment.Refund(amount);
        audit.Record(db, new AuditRecord(
            AuditActions.PaymentRefunded, nameof(Payment), payment.Id,
            Before: new { refunded = refundedBefore },
            After: new { refunded = payment.RefundedAmount, amount, paid = payment.Amount },
            Reason: reason, SubjectGymUserId: payment.GymUserId, OwnerOnly: true));
        db.Refunds.Add(PaymentRefund.Create(payment.GymId, payment.Id, amount, reason, tenant.GymUserId!.Value, refundRef, clock.GetUtcNow()));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(PaymentResponse.From(payment));
    }

    private static async Task<Ok<PaymentPage>> ListAsync(
        ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, CancellationToken cancellationToken,
        Guid? gymUserId = null, DateTimeOffset? from = null, DateTimeOffset? to = null, int page = 1, int pageSize = 25)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.Payments.AsNoTracking();
        if (gymUserId is { } who)
        {
            query = query.Where(p => p.GymUserId == who);
        }

        if (from is { } start)
        {
            query = query.Where(p => p.PaidAt >= start);
        }

        if (to is { } end)
        {
            query = query.Where(p => p.PaidAt < end);
        }

        var total = await query.CountAsync(cancellationToken);
        var payments = await query.OrderByDescending(p => p.PaidAt).ThenByDescending(p => p.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);

        var gymUserIds = payments.Select(p => p.GymUserId).Concat(payments.Select(p => p.RecordedByGymUserId).OfType<Guid>()).Distinct().ToList();
        var people = (await tenancy.GetGymUsersAsync(tenant.GymId!.Value, gymUserIds, cancellationToken)).ToDictionary(g => g.Id, g => g.UserId);
        var contacts = (await identity.GetContactsAsync([.. people.Values.Distinct()], cancellationToken)).ToDictionary(c => c.UserId);
        string? NameOf(Guid? id) =>
            id is { } gu && people.TryGetValue(gu, out var userId) && contacts.TryGetValue(userId, out var c) ? $"{c.FirstName} {c.LastName}" : null;

        return TypedResults.Ok(new PaymentPage(
            [.. payments.Select(p => new PaymentListItem(PaymentResponse.From(p), NameOf(p.GymUserId) ?? "", NameOf(p.RecordedByGymUserId)))],
            page, pageSize, total));
    }
}
