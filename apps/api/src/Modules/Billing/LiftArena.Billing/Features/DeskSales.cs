using FluentValidation;
using LiftArena.Billing.Domain;
using LiftArena.Billing.Payments;
using LiftArena.Billing.Persistence;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Auditing;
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

namespace LiftArena.Billing.Features;

/// <param name="StartsOn">The gym's local date; empty or today = starts now. Later dates pre-sell (e.g. when the current plan ends).</param>
/// <param name="TrainerGymUserId">Required for offers with semi-personal training (#37).</param>
internal sealed record SellPlanRequest(Guid PlanId, PaymentMethod Method, DateOnly? StartsOn = null, Guid? TrainerGymUserId = null);

internal sealed record RenewPlanRequest(PaymentMethod Method);

/// <param name="RefundedAmount">Given back so far (#36); zero if nothing.</param>
internal sealed record PaymentResponse(
    Guid Id, Guid GymUserId, Guid? MemberPlanId, Guid ReceiptId, Money Amount, PaymentKind Kind, PaymentMethod Method, PaymentStatus Status,
    string Description, DateTimeOffset PaidAt, Money RefundedAmount)
{
    public static PaymentResponse From(Payment p) =>
        new(p.Id, p.GymUserId, p.MemberPlanId, p.ReceiptId, p.Amount, p.Kind, p.Method, p.Status, p.Description, p.PaidAt, p.RefundedAmount);
}

internal sealed record SaleResponse(MemberPlanResponse Plan, IReadOnlyList<PaymentResponse> Payments, Money Total);

internal sealed class SellPlanValidator : AbstractValidator<SellPlanRequest>
{
    public SellPlanValidator() =>
        RuleFor(r => r.Method).Must(m => m is PaymentMethod.Cash or PaymentMethod.BankTransfer).WithErrorCode(BillingErrors.MethodInvalid);
}

internal sealed class RenewPlanValidator : AbstractValidator<RenewPlanRequest>
{
    public RenewPlanValidator() =>
        RuleFor(r => r.Method).Must(m => m is PaymentMethod.Cash or PaymentMethod.BankTransfer).WithErrorCode(BillingErrors.MethodInvalid);
}

/// <summary>
/// Selling at the desk (#33, flow 3 "pay cash at the front desk"): the staff member picks an offer and how the member
/// paid; the plan starts and the payments are recorded in one transaction, by that staff member. Idempotent: the
/// desk's double click or a retried request sells once. Front desk, managers and owners.
/// </summary>
internal static class DeskSalesEndpoints
{
    private const int MaxDaysAhead = 60;

    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/members/{gymUserId:guid}/plans", MemberPlansAsync).WithName("GetMemberPlans").WithTags("Memberships")
            .WithSummary("A member's plans with what's left (desk)").RequirePermission(Permissions.MembersRead);

        gym.MapPost("/members/{gymUserId:guid}/plans", SellAsync).WithName("SellPlan").WithTags("Memberships")
            .WithSummary("Sell an offer at the desk: cash or bank transfer (Idempotency-Key required)")
            .RequirePermission(Permissions.PaymentsRecord).WithValidation<SellPlanRequest>().WithIdempotency<BillingDbContext>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        gym.MapPost("/member-plans/{id:guid}/renew", RenewAsync).WithName("RenewPlan").WithTags("Memberships")
            .WithSummary("Renew a plan paid at the desk for one more period (Idempotency-Key required)")
            .RequirePermission(Permissions.PaymentsRecord).WithValidation<RenewPlanRequest>().WithIdempotency<BillingDbContext>()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Results<Ok<List<MemberPlanResponse>>, ProblemHttpResult>> MemberPlansAsync(
        Guid gymUserId, ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await tenancy.GetGymUserAsync(tenant.GymId!.Value, gymUserId, cancellationToken) is null)
        {
            return BillingErrors.MemberNotFound.ToProblem();
        }

        return TypedResults.Ok(await MemberPlanEndpoints.ForMemberAsync(db, tenancy, identity, tenant.GymId!.Value, gymUserId, clock.GetUtcNow(), cancellationToken));
    }

    private static async Task<Results<Created<SaleResponse>, ValidationProblem, ProblemHttpResult>> SellAsync(
        Guid gymUserId, SellPlanRequest request, ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity,
        IEnumerable<IPaymentProvider> providers, TimeProvider clock, IAuditLog audit, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        var now = clock.GetUtcNow();
        var member = await tenancy.GetGymUserAsync(gymId, gymUserId, cancellationToken);
        if (member is null || member.Status == "Left" || !member.Roles.Contains("Member"))
        {
            return BillingErrors.MemberNotFound.ToProblem();
        }

        if (member.Status == "Suspended")
        {
            return BillingErrors.MemberSuspended.ToProblem();
        }

        var plan = await db.Plans.FirstOrDefaultAsync(p => p.Id == request.PlanId && p.IsActive, cancellationToken);
        if (plan is null)
        {
            return BillingErrors.PlanNotFound.ToProblem(); // archived offers aren't sold
        }

        var gym = (await tenancy.GetGymByIdAsync(gymId, cancellationToken))!;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(gym.DefaultTimeZone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        if (request.StartsOn is { } day && (day < today || day > today.AddDays(MaxDaysAhead)))
        {
            return ValidationProblems.Field("startsOn", BillingErrors.StartInvalid);
        }

        var startsAt = request.StartsOn is { } later && later > today ? LocalMidnight(later, zone) : now;

        // A running plan of the same offer that overlaps the new one: renew that instead.
        var history = await db.MemberPlans.Where(m => m.GymUserId == gymUserId && m.Status != MemberPlanStatus.Incomplete).ToListAsync(cancellationToken);
        if (history.Any(m => m.PlanId == plan.Id && m.Status is not (MemberPlanStatus.Cancelled or MemberPlanStatus.Expired) && m.CurrentPeriodEnd > startsAt))
        {
            return BillingErrors.PlanAlreadyActive.ToProblem();
        }

        // The trainer check locks that trainer until commit, so the transaction spans the check and the save.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var (trainer, trainerError, trainerField) = await TrainerChoice.CheckAsync(db, tenancy, gymId, plan, request.TrainerGymUserId, startsAt, now, cancellationToken);
        if (trainerField is not null)
        {
            return ValidationProblems.Field(trainerField, request.TrainerGymUserId is null ? BillingErrors.TrainerRequired : BillingErrors.TrainerInvalid);
        }

        if (trainerError is not null)
        {
            return trainerError.ToProblem();
        }

        var provider = providers.First(p => p.Handles(request.Method));
        var memberPlan = MemberPlan.Start(gymId, gymUserId, plan, provider.Kind, startsAt);
        memberPlan.ChooseTrainer(trainer);
        var receiptId = Guid.CreateVersion7();
        List<Payment> payments = [Payment.Manual(gymId, gymUserId, memberPlan.Id, receiptId, plan.Price, PaymentKind.Plan, request.Method, tenant.GymUserId!.Value, plan.Name, now)];

        // The joining fee only the first time this person buys this offer, never on renewals or later purchases.
        if (plan.JoiningFee.Amount > 0 && history.All(m => m.PlanId != plan.Id))
        {
            var label = gym.DefaultLanguage == "mk" ? "уписнина" : "joining fee";
            payments.Add(Payment.Manual(gymId, gymUserId, memberPlan.Id, receiptId, plan.JoiningFee, PaymentKind.JoiningFee, request.Method, tenant.GymUserId!.Value, $"{plan.Name} · {label}", now));
        }

        foreach (var payment in payments)
        {
            await provider.CollectAsync(new PaymentRequest(gymId, gymUserId, memberPlan.Id, payment.Amount, request.Method, payment.Description), cancellationToken);
        }

        memberPlan.Paid(receiptId, now);
        db.MemberPlans.Add(memberPlan);
        db.Payments.AddRange(payments);
        foreach (var payment in payments)
        {
            RecordPayment(db, audit, payment, plan.Name);
        }

        if (trainer is { } trainerId)
        {
            db.TrainerAssignments.Add(TrainerAssignment.SemiPersonal(memberPlan, trainerId)); // paid at the desk: the assignment starts with the plan
        }

        await db.SaveChangesAsync(cancellationToken); // plan, payments, assignment and the receipt event: all or nothing
        await transaction.CommitAsync(cancellationToken);

        var plans = await MemberPlanEndpoints.ForMemberAsync(db, tenancy, identity, gymId, gymUserId, now, cancellationToken);
        var total = payments.Aggregate(Money.Zero(plan.Price.Currency), (sum, p) => sum + p.Amount);
        return TypedResults.Created(
            $"/api/v1/gyms/{gymId}/member-plans/{memberPlan.Id}",
            new SaleResponse(plans.Single(p => p.Id == memberPlan.Id), [.. payments.Select(PaymentResponse.From)], total));
    }

    private static async Task<Results<Ok<SaleResponse>, ProblemHttpResult>> RenewAsync(
        Guid id, RenewPlanRequest request, ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, TimeProvider clock,
        IAuditLog audit, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        var now = clock.GetUtcNow();
        if (await db.MemberPlans.FirstOrDefaultAsync(m => m.Id == id && m.Status != MemberPlanStatus.Incomplete, cancellationToken) is not { } memberPlan)
        {
            return BillingErrors.MemberPlanNotFound.ToProblem();
        }

        var plan = await db.Plans.SingleAsync(p => p.Id == memberPlan.PlanId, cancellationToken);
        if (plan.BillingType != BillingType.Recurring || memberPlan.Provider != PaymentProviderKind.Manual || memberPlan.Status == MemberPlanStatus.Cancelled)
        {
            return BillingErrors.CantRenew.ToProblem();
        }

        // Members keep the price they bought at, even if the offer's price changed (or the offer was archived).
        var receiptId = Guid.CreateVersion7();
        var payment = Payment.Manual(gymId, memberPlan.GymUserId, memberPlan.Id, receiptId, memberPlan.Price, PaymentKind.Plan, request.Method, tenant.GymUserId!.Value, plan.Name, now);
        memberPlan.Renew(plan, now);
        memberPlan.Paid(receiptId, now);
        db.Payments.Add(payment);
        RecordPayment(db, audit, payment, plan.Name);
        await db.SaveChangesAsync(cancellationToken);

        var plans = await MemberPlanEndpoints.ForMemberAsync(db, tenancy, identity, gymId, memberPlan.GymUserId, now, cancellationToken);
        return TypedResults.Ok(new SaleResponse(plans.Single(p => p.Id == memberPlan.Id), [PaymentResponse.From(payment)], payment.Amount));
    }

    private static DateTimeOffset LocalMidnight(DateOnly date, TimeZoneInfo zone)
    {
        var midnight = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(midnight, zone.GetUtcOffset(midnight)).ToUniversalTime(); // Postgres timestamptz takes UTC only
    }

    /// <summary>Cash and bank transfers are audited (#182): card payments are recorded by Stripe, these only by a person.</summary>
    private static void RecordPayment(BillingDbContext db, IAuditLog audit, Payment payment, string offer) =>
        audit.Record(db, new AuditRecord(
            AuditActions.PaymentRecorded, nameof(Payment), payment.Id,
            After: new { offer, amount = payment.Amount, method = payment.Method, kind = payment.Kind },
            SubjectGymUserId: payment.GymUserId, OwnerOnly: true));
}
