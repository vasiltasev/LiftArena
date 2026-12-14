using LiftArena.Billing.Contracts;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Billing.Domain;

internal enum TrainerAssignmentType
{
    /// <summary>Chosen when buying an offer with a semi-personal service; tied to that plan.</summary>
    SemiPersonal,

    /// <summary>Created when the first personal training appointment with this trainer is confirmed (#129); runs on, kept as history.</summary>
    Personal,
}

/// <summary>
/// Which trainer looks after which member (#37, ERD "TrainerAssignment"). A semi-personal assignment starts when its plan
/// is paid (desk sale, or Stripe's first paid webhook) and ends when the plan ends; rows are kept as history.
/// </summary>
internal sealed class TrainerAssignment : Entity, ITenantScoped
{
    private TrainerAssignment(Guid gymId, Guid trainerGymUserId, Guid memberGymUserId, TrainerAssignmentType type)
    {
        GymId = gymId;
        TrainerGymUserId = trainerGymUserId;
        MemberGymUserId = memberGymUserId;
        Type = type;
    }

    public Guid GymId { get; private set; }

    public Guid TrainerGymUserId { get; private set; }

    public Guid MemberGymUserId { get; private set; }

    public TrainerAssignmentType Type { get; private set; }

    public Guid? MemberPlanId { get; private set; }

    public DateTimeOffset StartsAt { get; private set; }

    /// <summary>Null while it runs.</summary>
    public DateTimeOffset? EndsAt { get; private set; }

    /// <summary>A manager's immediate reassignment (#130): who, and why. Kept until the audit log (Phase 4).</summary>
    public Guid? AssignedByGymUserId { get; private set; }

    public string? AssignReason { get; private set; }

    /// <summary>
    /// The member's next trainer from the renewal (#130, flow 9): this assignment starts then, the current one ends then.
    /// Until the renewal it can be cancelled; it counts towards the new trainer's limit on and after that date.
    /// </summary>
    public static TrainerAssignment NextTrainer(TrainerAssignment current, Guid trainerGymUserId, DateTimeOffset renewal, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(current);
        current.EndsAt = renewal;
        var next = new TrainerAssignment(current.GymId, trainerGymUserId, current.MemberGymUserId, TrainerAssignmentType.SemiPersonal)
        {
            MemberPlanId = current.MemberPlanId,
            StartsAt = renewal,
        };
        next.Raise(new TrainerChangeScheduled(current.MemberPlanId!.Value, current.MemberGymUserId, current.TrainerGymUserId, trainerGymUserId, renewal, now));
        return next;
    }

    /// <summary>Undoes <see cref="NextTrainer"/>: the current trainer stays (the caller deletes the future row).</summary>
    public void CancelNext(TrainerAssignment next, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(next);
        EndsAt = null;
        Raise(new TrainerChangeCancelled(next.MemberPlanId!.Value, MemberGymUserId, TrainerGymUserId, next.TrainerGymUserId, now));
    }

    /// <summary>A manager moves the member now (#130): the current assignment ends, this one starts.</summary>
    public static TrainerAssignment Reassigned(MemberPlan plan, Guid? fromTrainer, Guid trainerGymUserId, Guid by, string reason, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var next = new TrainerAssignment(plan.GymId, trainerGymUserId, plan.GymUserId, TrainerAssignmentType.SemiPersonal)
        {
            MemberPlanId = plan.Id,
            StartsAt = now,
            AssignedByGymUserId = by,
            AssignReason = reason,
        };
        next.Raise(new TrainerReassigned(plan.Id, plan.GymUserId, fromTrainer, trainerGymUserId, by, reason, now));
        return next;
    }

    /// <summary>A planned change follows the renewal date when a freeze moves it (#36).</summary>
    public static void MoveSwitch(TrainerAssignment current, TrainerAssignment next, DateTimeOffset renewal)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(next);
        current.EndsAt = renewal;
        next.StartsAt = renewal;
    }

    public static TrainerAssignment SemiPersonal(MemberPlan plan, Guid trainerGymUserId)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new(plan.GymId, trainerGymUserId, plan.GymUserId, TrainerAssignmentType.SemiPersonal) { MemberPlanId = plan.Id, StartsAt = plan.StartedAt };
    }

    public static TrainerAssignment Personal(Guid gymId, Guid trainerGymUserId, Guid memberGymUserId, DateTimeOffset at) =>
        new(gymId, trainerGymUserId, memberGymUserId, TrainerAssignmentType.Personal) { StartsAt = at };

    /// <summary>Ends it at <paramref name="at"/>, or keeps an earlier end (e.g. a planned change ends it sooner).</summary>
    public void End(DateTimeOffset at) => EndsAt = EndsAt is { } end && end < at ? end : at;
}

/// <summary>
/// How many semi-personal members a trainer has on a given day (#37), as a pure function. A member counts while their
/// assignment runs and their plan does: a recurring plan that isn't set to end counts on future days too (it renews), a
/// plan that ends before the day doesn't. Card checkouts still waiting for Stripe (Incomplete, younger than
/// <see cref="CheckoutHold"/>) hold their place, so two members can't both take a trainer's last place while paying.
/// </summary>
internal static class TrainerLoad
{
    public static readonly TimeSpan CheckoutHold = TimeSpan.FromMinutes(30);

    public static Dictionary<Guid, int> Count(
        IEnumerable<TrainerAssignment> assignments, IReadOnlyDictionary<Guid, (MemberPlan MemberPlan, Plan Plan)> plans,
        DateTimeOffset dayStart, DateTimeOffset dayEnd, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plans);
        var counts = new Dictionary<Guid, int>();
        foreach (var a in assignments.Where(a => a.Type == TrainerAssignmentType.SemiPersonal && a.StartsAt < dayEnd && (a.EndsAt is null || a.EndsAt > dayStart)))
        {
            if (a.MemberPlanId is { } id && plans.TryGetValue(id, out var p) && Runs(p.MemberPlan, p.Plan, dayStart, now))
            {
                counts[a.TrainerGymUserId] = counts.GetValueOrDefault(a.TrainerGymUserId) + 1;
            }
        }

        foreach (var (memberPlan, _) in plans.Values.Where(p => p.MemberPlan.IsIncomplete && p.MemberPlan.TrainerGymUserId is not null && p.MemberPlan.CreatedAt > now - CheckoutHold))
        {
            counts[memberPlan.TrainerGymUserId!.Value] = counts.GetValueOrDefault(memberPlan.TrainerGymUserId!.Value) + 1;
        }

        return counts;
    }

    private static bool Runs(MemberPlan memberPlan, Plan plan, DateTimeOffset dayStart, DateTimeOffset now)
    {
        if (memberPlan.Status is MemberPlanStatus.Cancelled or MemberPlanStatus.Expired or MemberPlanStatus.Incomplete)
        {
            return false;
        }

        if (memberPlan.StartedAt <= now && memberPlan.EffectiveStatus(now) == MemberPlanStatus.Expired)
        {
            return false; // ran out already (e.g. a desk plan that wasn't renewed)
        }

        return memberPlan.CurrentPeriodEnd > dayStart || (plan.BillingType == BillingType.Recurring && !memberPlan.CancelAtPeriodEnd);
    }
}
