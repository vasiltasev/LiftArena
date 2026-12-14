using LiftArena.Billing.Domain;
using LiftArena.Billing.Persistence;
using LiftArena.Scheduling.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LiftArena.Billing.Features;

/// <summary>
/// Outbox handler (#129, CLAUDE.md Module 2 "TrainerAssignment"): the first confirmed appointment with a trainer makes
/// that member one of the trainer's personal clients (their "My members", workout logging in Phase 4). Only trainers:
/// a massage with a specialist assigns nobody. Once per trainer and member; the row stays as history.
/// </summary>
internal sealed class AssignPersonalClient(BillingDbContext db, ITenantContext tenant, ITenancyApi tenancy) : IDomainEventHandler<AppointmentConfirmed>
{
    public async Task HandleAsync(AppointmentConfirmed domainEvent, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        var provider = await tenancy.GetGymUserAsync(gymId, domainEvent.ProviderGymUserId, cancellationToken);
        if (provider is null || !provider.Roles.Contains("Trainer"))
        {
            return;
        }

        if (await db.TrainerAssignments.AnyAsync(
            a => a.TrainerGymUserId == domainEvent.ProviderGymUserId && a.MemberGymUserId == domainEvent.MemberGymUserId
                && a.Type == TrainerAssignmentType.Personal && a.EndsAt == null,
            cancellationToken))
        {
            return; // already their client: later appointments change nothing
        }

        db.TrainerAssignments.Add(TrainerAssignment.Personal(gymId, domainEvent.ProviderGymUserId, domainEvent.MemberGymUserId, domainEvent.OccurredAt));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two confirmations handled at the same moment: the other one created it.
        }
    }
}
