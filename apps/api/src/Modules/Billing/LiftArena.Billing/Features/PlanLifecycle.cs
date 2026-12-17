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
using Microsoft.Extensions.Options;

namespace LiftArena.Billing.Features;

internal sealed record CancelPlanRequest(string? Reason);

internal sealed record OverrideCommitmentRequest(string Reason);

/// <param name="StartsOn">The gym's local date, today or later, inside the paid period.</param>
/// <param name="EndsOn">The last frozen day (included).</param>
internal sealed record FreezePlanRequest(DateOnly StartsOn, DateOnly EndsOn, string? Reason);

/// <summary>What the Payment Sheet needs in setup mode to save a new card on the gym's Stripe account.</summary>
internal sealed record PaymentMethodSetupResponse(string ClientSecret, string StripeAccountRef, string PublishableKey);

internal sealed class CancelPlanValidator : AbstractValidator<CancelPlanRequest>
{
    public CancelPlanValidator() => RuleFor(r => r.Reason).MaximumLength(500).WithErrorCode(BillingErrors.ReasonTooLong);
}

internal sealed class OverrideCommitmentValidator : AbstractValidator<OverrideCommitmentRequest>
{
    public OverrideCommitmentValidator()
    {
        RuleFor(r => r.Reason).NotEmpty().WithErrorCode(BillingErrors.ReasonRequired);
        RuleFor(r => r.Reason).MaximumLength(500).WithErrorCode(BillingErrors.ReasonTooLong);
    }
}

internal sealed class FreezePlanValidator : AbstractValidator<FreezePlanRequest>
{
    public FreezePlanValidator() => RuleFor(r => r.Reason).MaximumLength(500).WithErrorCode(BillingErrors.ReasonTooLong);
}

/// <summary>
/// The life of a plan after it's bought (#36, flow 7):
/// <list type="bullet">
/// <item>cancel at the end of the paid period and undo it (the member, or the desk for them), blocked before the minimum
/// commitment unless an Owner or Manager overrode it;</item>
/// <item>freeze for some days within the offer's yearly limit: the paid period moves by those days (Stripe moves the next
/// charge), and the plan isn't usable while frozen;</item>
/// <item>a new card for the member's card subscriptions.</item>
/// </list>
/// For card plans Stripe is changed first and our row second: if saving fails, repeating the request sets the same values
/// on Stripe again (they are absolute: "cancel at period end", "next charge on date X").
/// </summary>
internal static class PlanLifecycleEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapPost("/member-plans/{id:guid}/cancel", CancelAsync).WithName("CancelMemberPlan").WithTags("Memberships")
            .WithSummary("End the plan at the end of its paid period (its owner, or desk staff)")
            .RequirePermission(Permissions.OwnPlansRead).WithValidation<CancelPlanRequest>()
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapPost("/member-plans/{id:guid}/undo-cancel", UndoCancelAsync).WithName("UndoCancelMemberPlan").WithTags("Memberships")
            .WithSummary("Keep a plan that was set to end").RequirePermission(Permissions.OwnPlansRead)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapPost("/member-plans/{id:guid}/override-commitment", OverrideCommitmentAsync).WithName("OverrideCommitment").WithTags("Memberships")
            .WithSummary("Let the member cancel before the minimum commitment ends (Owner, Manager; the reason is kept)")
            .RequirePermission(Permissions.CommitmentOverride).WithValidation<OverrideCommitmentRequest>()
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapPost("/member-plans/{id:guid}/freeze", FreezeAsync).WithName("FreezeMemberPlan").WithTags("Memberships")
            .WithSummary("Freeze the plan for some days: its paid period moves by as many days")
            .RequirePermission(Permissions.OwnPlansRead).WithValidation<FreezePlanRequest>()
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapDelete("/member-plans/{id:guid}/freezes/{freezeId:guid}", UnfreezeAsync).WithName("UnfreezeMemberPlan").WithTags("Memberships")
            .WithSummary("Remove an upcoming freeze, or end the current one today (the unused days come off the period again)")
            .RequirePermission(Permissions.OwnPlansRead)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapPost("/me/payment-method", UpdateCardAsync).WithName("UpdateMyPaymentMethod").WithTags("Memberships")
            .WithSummary("Save a new card for my card plans (Payment Sheet in setup mode; Stripe's webhook switches the plans to it)")
            .RequirePermission(Permissions.OwnPlansRead).ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<Results<Ok<MemberPlanResponse>, ProblemHttpResult>> CancelAsync(
        Guid id, CancelPlanRequest request, ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, IServiceProvider services, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (await FindAsync(db, tenant, id, cancellationToken) is not { } memberPlan)
        {
            return BillingErrors.MemberPlanNotFound.ToProblem();
        }

        var plan = await db.Plans.SingleAsync(p => p.Id == memberPlan.PlanId, cancellationToken);
        if (!memberPlan.CancelAtPeriodEnd)
        {
            if (memberPlan.CheckCancel(plan, now) is { } error)
            {
                return error.ToProblem();
            }

            var (gateway, account) = await StripeAsync(db, services, memberPlan, cancellationToken);
            if (gateway is not null)
            {
                await gateway.SetCancelAtPeriodEndAsync(account!, memberPlan.StripeSubscriptionRef!, true, cancellationToken);
            }

            memberPlan.CancelAtEndOfPeriod(string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim());
            await TrainerChangeEndpoints.DropPendingAsync(db, memberPlan.Id, now, cancellationToken); // no renewal, no new trainer (#130)
            await db.SaveChangesAsync(cancellationToken);
        }

        return TypedResults.Ok(await ResponseAsync(db, tenancy, identity, tenant, memberPlan, now, cancellationToken)); // asking twice is fine
    }

    private static async Task<Results<Ok<MemberPlanResponse>, ProblemHttpResult>> UndoCancelAsync(
        Guid id, ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, IServiceProvider services, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (await FindAsync(db, tenant, id, cancellationToken) is not { } memberPlan)
        {
            return BillingErrors.MemberPlanNotFound.ToProblem();
        }

        if (!memberPlan.CancelAtPeriodEnd || !memberPlan.IsRunning(now))
        {
            return BillingErrors.NotCancelling.ToProblem();
        }

        var (gateway, account) = await StripeAsync(db, services, memberPlan, cancellationToken);
        if (gateway is not null)
        {
            await gateway.SetCancelAtPeriodEndAsync(account!, memberPlan.StripeSubscriptionRef!, false, cancellationToken);
        }

        memberPlan.UndoCancel();
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ResponseAsync(db, tenancy, identity, tenant, memberPlan, now, cancellationToken));
    }

    private static async Task<Results<Ok<MemberPlanResponse>, ProblemHttpResult>> OverrideCommitmentAsync(
        Guid id, OverrideCommitmentRequest request, ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, TimeProvider clock,
        IAuditLog audit, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (await db.MemberPlans.FirstOrDefaultAsync(m => m.Id == id && m.Status != MemberPlanStatus.Incomplete, cancellationToken) is not { } memberPlan)
        {
            return BillingErrors.MemberPlanNotFound.ToProblem();
        }

        if (!memberPlan.IsRunning(now) || memberPlan.CommitmentEndsAt is null || memberPlan.CommitmentEndsAt <= memberPlan.CurrentPeriodEnd)
        {
            return BillingErrors.NoCommitment.ToProblem();
        }

        // Kept on the plan (who, when, why) and in the audit log (#182).
        memberPlan.OverrideCommitment(tenant.GymUserId!.Value, request.Reason.Trim(), now);
        var offer = await db.Plans.Where(p => p.Id == memberPlan.PlanId).Select(p => p.Name).SingleAsync(cancellationToken);
        audit.Record(db, new AuditRecord(
            AuditActions.CommitmentOverridden, nameof(MemberPlan), memberPlan.Id,
            After: new { offer, commitmentEndsAt = memberPlan.CommitmentEndsAt },
            Reason: request.Reason, SubjectGymUserId: memberPlan.GymUserId, OwnerOnly: true));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ResponseAsync(db, tenancy, identity, tenant, memberPlan, now, cancellationToken));
    }

    private static async Task<Results<Ok<MemberPlanResponse>, ValidationProblem, ProblemHttpResult>> FreezeAsync(
        Guid id, FreezePlanRequest request, ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, IServiceProvider services, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (await FindAsync(db, tenant, id, cancellationToken) is not { } memberPlan)
        {
            return BillingErrors.MemberPlanNotFound.ToProblem();
        }

        var plan = await db.Plans.SingleAsync(p => p.Id == memberPlan.PlanId, cancellationToken);
        var history = await db.Freezes.Where(f => f.MemberPlanId == id).ToListAsync(cancellationToken);
        var zone = await ZoneAsync(tenancy, tenant, cancellationToken);
        var (freeze, error, field) = FreezeRules.Check(memberPlan, plan, history, request.StartsOn, request.EndsOn, now, zone);
        if (field is not null)
        {
            return ValidationProblems.Field(field, BillingErrors.FreezeDatesInvalid);
        }

        if (error is not null)
        {
            return error.ToProblem();
        }

        memberPlan.Freeze(freeze!.From, freeze.Until, freeze.Days);
        var (gateway, account) = await StripeAsync(db, services, memberPlan, cancellationToken);
        if (gateway is not null)
        {
            await gateway.MoveNextChargeAsync(account!, memberPlan.StripeSubscriptionRef!, memberPlan.CurrentPeriodEnd, cancellationToken);
        }

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        db.Freezes.Add(MembershipFreeze.Create(memberPlan.GymId, memberPlan.Id, request.StartsOn, request.EndsOn, reason, tenant.GymUserId!.Value));
        await TrainerChangeEndpoints.FollowRenewalAsync(db, memberPlan, now, cancellationToken); // a planned trainer change moves with the renewal
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ResponseAsync(db, tenancy, identity, tenant, memberPlan, now, cancellationToken));
    }

    private static async Task<Results<Ok<MemberPlanResponse>, ProblemHttpResult>> UnfreezeAsync(
        Guid id, Guid freezeId, ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, IServiceProvider services, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (await FindAsync(db, tenant, id, cancellationToken) is not { } memberPlan)
        {
            return BillingErrors.MemberPlanNotFound.ToProblem();
        }

        var zone = await ZoneAsync(tenancy, tenant, cancellationToken);
        var freeze = await db.Freezes.FirstOrDefaultAsync(f => f.Id == freezeId && f.MemberPlanId == id, cancellationToken);
        if (freeze is null || GymTime.LocalMidnight(freeze.EndsOn.AddDays(1), zone) <= now || !memberPlan.IsRunning(now))
        {
            return BillingErrors.FreezeNotFound.ToProblem(); // past freezes stay as they were
        }

        // Not started, or started today: all its days come back. Under way: today and later come back.
        var today = GymTime.Today(now, zone);
        if (freeze.StartsOn >= today)
        {
            memberPlan.EndFreeze(null, freeze.Days);
            db.Freezes.Remove(freeze);
        }
        else
        {
            var lastDay = today.AddDays(-1);
            var given = freeze.EndsOn.DayNumber - lastDay.DayNumber;
            freeze.EndEarly(lastDay);
            memberPlan.EndFreeze(GymTime.LocalMidnight(today, zone), given);
        }

        var (gateway, account) = await StripeAsync(db, services, memberPlan, cancellationToken);
        if (gateway is not null)
        {
            await gateway.MoveNextChargeAsync(account!, memberPlan.StripeSubscriptionRef!, memberPlan.CurrentPeriodEnd, cancellationToken);
        }

        await TrainerChangeEndpoints.FollowRenewalAsync(db, memberPlan, now, cancellationToken); // a planned trainer change moves with the renewal
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ResponseAsync(db, tenancy, identity, tenant, memberPlan, now, cancellationToken));
    }

    private static async Task<Results<Ok<PaymentMethodSetupResponse>, ProblemHttpResult>> UpdateCardAsync(
        ITenantContext tenant, BillingDbContext db, IServiceProvider services, IOptions<StripeOptions> stripe, TimeProvider clock, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        var gymUserId = tenant.GymUserId!.Value;
        var now = clock.GetUtcNow();
        var account = await db.PaymentAccounts.FirstOrDefaultAsync(cancellationToken);
        if (!stripe.Value.IsConfigured || account is null)
        {
            return BillingErrors.CardPaymentsUnavailable.ToProblem();
        }

        var customer = await db.StripeCustomers.FirstOrDefaultAsync(c => c.GymUserId == gymUserId, cancellationToken);
        var cardPlans = await db.MemberPlans
            .Where(m => m.GymUserId == gymUserId && m.StripeSubscriptionRef != null && m.Status != MemberPlanStatus.Incomplete
                && m.Status != MemberPlanStatus.Cancelled && m.Status != MemberPlanStatus.Expired && m.CurrentPeriodEnd > now)
            .AnyAsync(cancellationToken);
        if (customer is null || !cardPlans)
        {
            return BillingErrors.NoCardPlan.ToProblem();
        }

        var metadata = new Dictionary<string, string> { [StripeMetadata.GymId] = gymId.ToString(), [StripeMetadata.GymUserId] = gymUserId.ToString() };
        var setup = await services.GetRequiredService<IStripeGateway>().CreateSetupIntentAsync(account.StripeAccountRef, customer.CustomerRef, metadata, cancellationToken);
        return TypedResults.Ok(new PaymentMethodSetupResponse(setup.ClientSecret, account.StripeAccountRef, stripe.Value.PublishableKey ?? ""));
    }

    /// <summary>The plan, if the caller owns it or works at the desk; anyone else's plan looks exactly like a missing one.</summary>
    internal static async Task<MemberPlan?> FindAsync(BillingDbContext db, ITenantContext tenant, Guid id, CancellationToken cancellationToken)
    {
        var memberPlan = await db.MemberPlans.FirstOrDefaultAsync(m => m.Id == id && m.Status != MemberPlanStatus.Incomplete, cancellationToken);
        return memberPlan is not null && (memberPlan.GymUserId == tenant.GymUserId || tenant.HasPermission(Permissions.PaymentsRecord)) ? memberPlan : null;
    }

    /// <summary>A card subscription's gateway and the gym's account; (null, null) for plans paid at the desk or one-time card passes.</summary>
    private static async Task<(IStripeGateway? Gateway, string? Account)> StripeAsync(
        BillingDbContext db, IServiceProvider services, MemberPlan memberPlan, CancellationToken cancellationToken)
    {
        if (memberPlan.StripeSubscriptionRef is null)
        {
            return (null, null);
        }

        var account = await db.PaymentAccounts.SingleAsync(cancellationToken);
        return (services.GetRequiredService<IStripeGateway>(), account.StripeAccountRef);
    }

    private static async Task<TimeZoneInfo> ZoneAsync(ITenancyApi tenancy, ITenantContext tenant, CancellationToken cancellationToken) =>
        TimeZoneInfo.FindSystemTimeZoneById((await tenancy.GetGymByIdAsync(tenant.GymId!.Value, cancellationToken))?.DefaultTimeZone ?? "Europe/Skopje");

    internal static async Task<MemberPlanResponse> ResponseAsync(
        BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, ITenantContext tenant, MemberPlan memberPlan, DateTimeOffset now, CancellationToken cancellationToken) =>
        (await MemberPlanEndpoints.ForMemberAsync(db, tenancy, identity, tenant.GymId!.Value, memberPlan.GymUserId, now, cancellationToken)).Single(p => p.Id == memberPlan.Id);
}
