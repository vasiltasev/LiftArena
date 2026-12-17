using FluentValidation;
using LiftArena.Billing.Domain;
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

namespace LiftArena.Billing.Features;

internal sealed record TrainerChangeRequest(Guid TrainerGymUserId);

internal sealed record ReassignTrainerRequest(Guid TrainerGymUserId, string Reason);

internal sealed class ReassignTrainerValidator : AbstractValidator<ReassignTrainerRequest>
{
    public ReassignTrainerValidator() =>
        RuleFor(r => r.Reason).Must(r => !string.IsNullOrWhiteSpace(r)).WithErrorCode("common.required").MaximumLength(500).WithErrorCode("common.too_long");
}

/// <summary>
/// Changing the semi-personal trainer (#130, flow 9). The member picks the next trainer for the renewal: the current
/// assignment ends then and a future-dated one starts then, so the new trainer's limit is checked for that date with
/// every other future change already counted (the #37 load rules), under the same per-trainer lock as a purchase. The
/// change can be cancelled until the renewal; a plan that won't renew drops it. A manager can move a member at once.
/// </summary>
internal static class TrainerChangeEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapPost("/member-plans/{id:guid}/trainer-change", ScheduleAsync).WithName("ScheduleTrainerChange").WithTags("Memberships")
            .WithSummary("Choose another semi-personal trainer from the next renewal (plan owner)").RequirePermission(Permissions.OwnPlansRead)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapDelete("/member-plans/{id:guid}/trainer-change", CancelAsync).WithName("CancelTrainerChange").WithTags("Memberships")
            .WithSummary("Keep the current trainer: cancel the planned change (plan owner)").RequirePermission(Permissions.OwnPlansRead)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapPost("/member-plans/{id:guid}/reassign-trainer", ReassignAsync).WithName("ReassignTrainer").WithTags("Memberships")
            .WithSummary("Move the member to another trainer now, with a reason (Owner, Manager)").RequirePermission(Permissions.TrainersReassign)
            .WithValidation<ReassignTrainerRequest>()
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<Results<Ok<MemberPlanResponse>, ValidationProblem, ProblemHttpResult>> ScheduleAsync(
        Guid id, TrainerChangeRequest request, ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (await PlanLifecycleEndpoints.FindAsync(db, tenant, id, cancellationToken) is not { } memberPlan)
        {
            return BillingErrors.MemberPlanNotFound.ToProblem();
        }

        var plan = await db.Plans.Include(p => p.Entitlements).SingleAsync(p => p.Id == memberPlan.PlanId, cancellationToken);
        if (plan.BillingType != BillingType.Recurring || memberPlan.CancelAtPeriodEnd || !memberPlan.IsRunning(now))
        {
            return BillingErrors.PlanNotRenewing.ToProblem();
        }

        var (current, next) = await AssignmentsAsync(db, memberPlan.Id, now, cancellationToken);
        if (current is null)
        {
            return BillingErrors.NoTrainerOnPlan.ToProblem();
        }

        if (next is not null)
        {
            return BillingErrors.TrainerChangePending.ToProblem();
        }

        if (current.TrainerGymUserId == request.TrainerGymUserId)
        {
            return BillingErrors.SameTrainer.ToProblem();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var renewal = memberPlan.CurrentPeriodEnd;
        var (trainer, full, field) = await TrainerChoice.CheckAsync(db, tenancy, tenant.GymId!.Value, plan, request.TrainerGymUserId, renewal, now, cancellationToken);
        if (field is not null)
        {
            return ValidationProblems.Field(field, BillingErrors.TrainerInvalid);
        }

        if (full is not null)
        {
            return full.ToProblem();
        }

        db.TrainerAssignments.Add(TrainerAssignment.NextTrainer(current, trainer!.Value, renewal, now));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(await PlanLifecycleEndpoints.ResponseAsync(db, tenancy, identity, tenant, memberPlan, now, cancellationToken));
    }

    private static async Task<Results<Ok<MemberPlanResponse>, ProblemHttpResult>> CancelAsync(
        Guid id, ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (await PlanLifecycleEndpoints.FindAsync(db, tenant, id, cancellationToken) is not { } memberPlan)
        {
            return BillingErrors.MemberPlanNotFound.ToProblem();
        }

        if (!await DropPendingAsync(db, memberPlan.Id, now, cancellationToken))
        {
            return BillingErrors.NoTrainerChange.ToProblem();
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await PlanLifecycleEndpoints.ResponseAsync(db, tenancy, identity, tenant, memberPlan, now, cancellationToken));
    }

    private static async Task<Results<Ok<MemberPlanResponse>, ValidationProblem, ProblemHttpResult>> ReassignAsync(
        Guid id, ReassignTrainerRequest request, ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, TimeProvider clock,
        IAuditLog audit, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (await db.MemberPlans.FirstOrDefaultAsync(m => m.Id == id && m.Status != MemberPlanStatus.Incomplete, cancellationToken) is not { } memberPlan
            || !memberPlan.IsRunning(now))
        {
            return BillingErrors.MemberPlanNotFound.ToProblem();
        }

        var plan = await db.Plans.Include(p => p.Entitlements).SingleAsync(p => p.Id == memberPlan.PlanId, cancellationToken);
        var (current, _) = await AssignmentsAsync(db, memberPlan.Id, now, cancellationToken);
        if (current?.TrainerGymUserId == request.TrainerGymUserId)
        {
            return BillingErrors.SameTrainer.ToProblem();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var (trainer, full, field) = await TrainerChoice.CheckAsync(db, tenancy, tenant.GymId!.Value, plan, request.TrainerGymUserId, now, now, cancellationToken);
        if (field is not null)
        {
            return ValidationProblems.Field(field, BillingErrors.TrainerInvalid);
        }

        if (trainer is null)
        {
            return full?.ToProblem() ?? BillingErrors.NoTrainerOnPlan.ToProblem(); // not a semi-personal plan
        }

        if (full is not null)
        {
            return full.ToProblem();
        }

        await DropPendingAsync(db, memberPlan.Id, now, cancellationToken); // a manager's move replaces any planned change
        current?.End(now);
        db.TrainerAssignments.Add(TrainerAssignment.Reassigned(memberPlan, current?.TrainerGymUserId, trainer.Value, tenant.GymUserId!.Value, request.Reason.Trim(), now));
        memberPlan.ChangeTrainer(trainer.Value);
        var names = await NamesAsync(tenancy, identity, tenant.GymId!.Value, [.. new[] { current?.TrainerGymUserId, trainer }.OfType<Guid>()], cancellationToken);
        audit.Record(db, new AuditRecord(
            AuditActions.TrainerReassigned, nameof(MemberPlan), memberPlan.Id,
            Before: new { trainer = current is null ? null : names.GetValueOrDefault(current.TrainerGymUserId) },
            After: new { trainer = names.GetValueOrDefault(trainer.Value) },
            Reason: request.Reason, SubjectGymUserId: memberPlan.GymUserId));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(await PlanLifecycleEndpoints.ResponseAsync(db, tenancy, identity, tenant, memberPlan, now, cancellationToken));
    }

    /// <summary>Full names of people at the gym, for audit entries that must stay readable after staff leave.</summary>
    private static async Task<Dictionary<Guid, string>> NamesAsync(
        ITenancyApi tenancy, IIdentityApi identity, Guid gymId, List<Guid> gymUserIds, CancellationToken cancellationToken)
    {
        var people = await tenancy.GetGymUsersAsync(gymId, gymUserIds, cancellationToken);
        var contacts = (await identity.GetContactsAsync([.. people.Select(p => p.UserId)], cancellationToken)).ToDictionary(c => c.UserId);
        return people.Where(p => contacts.ContainsKey(p.UserId))
            .ToDictionary(p => p.Id, p => $"{contacts[p.UserId].FirstName} {contacts[p.UserId].LastName}".Trim());
    }

    /// <summary>The plan's running semi-personal assignment and its planned successor (starting after now), if any.</summary>
    public static async Task<(TrainerAssignment? Current, TrainerAssignment? Next)> AssignmentsAsync(
        BillingDbContext db, Guid memberPlanId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var rows = await db.TrainerAssignments
            .Where(a => a.MemberPlanId == memberPlanId && a.Type == TrainerAssignmentType.SemiPersonal && (a.EndsAt == null || a.EndsAt > now))
            .ToListAsync(cancellationToken);
        return (rows.Where(a => a.StartsAt <= now).MaxBy(a => a.StartsAt), rows.Where(a => a.StartsAt > now).MinBy(a => a.StartsAt));
    }

    /// <summary>Drops a planned change (member cancels it, or the plan won't renew); the caller saves. False when there's none.</summary>
    public static async Task<bool> DropPendingAsync(BillingDbContext db, Guid memberPlanId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var (current, next) = await AssignmentsAsync(db, memberPlanId, now, cancellationToken);
        if (next is null)
        {
            return false;
        }

        current?.CancelNext(next, now);
        db.TrainerAssignments.Remove(next);
        return true;
    }

    /// <summary>A freeze moved the renewal (#36): a planned change moves with it. The caller saves.</summary>
    public static async Task FollowRenewalAsync(BillingDbContext db, MemberPlan memberPlan, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var (current, next) = await AssignmentsAsync(db, memberPlan.Id, now, cancellationToken);
        if (current is not null && next is not null && next.StartsAt != memberPlan.CurrentPeriodEnd)
        {
            TrainerAssignment.MoveSwitch(current, next, memberPlan.CurrentPeriodEnd);
        }
    }
}
