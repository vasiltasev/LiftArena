using LiftArena.Billing.Domain;
using LiftArena.Billing.Persistence;
using LiftArena.Identity.Contracts;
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

/// <param name="Clients">Semi-personal members on that day.</param>
/// <param name="Available">Room for one more.</param>
internal sealed record TrainerResponse(Guid GymUserId, string FirstName, string LastName, int Clients, int MaxClients, bool Available);

/// <summary>
/// Trainers to choose from when buying an offer with semi-personal training (#37): every active trainer with how many
/// members they have on the given day and whether there's room, so the app can show full trainers as full.
/// </summary>
internal static class TrainerEndpoints
{
    public static void Map(RouteGroupBuilder gym) =>
        gym.MapGet("/trainers", ListAsync).WithName("GetTrainers").WithTags("Memberships")
            .WithSummary("Trainers with room for semi-personal members on a day (?availableOn=YYYY-MM-DD, default today)")
            .RequirePermission(Permissions.OwnPlansRead);

    private static async Task<Ok<List<TrainerResponse>>> ListAsync(
        ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, TimeProvider clock, CancellationToken cancellationToken,
        DateOnly? availableOn = null)
    {
        var gymId = tenant.GymId!.Value;
        var now = clock.GetUtcNow();
        var zone = await TrainerChoice.ZoneAsync(tenancy, gymId, cancellationToken);
        var trainers = await tenancy.GetTrainersAsync(gymId, cancellationToken);
        var counts = await TrainerChoice.LoadAsync(db, availableOn ?? GymTime.Today(now, zone), zone, now, cancellationToken);
        var contacts = (await identity.GetContactsAsync([.. trainers.Select(t => t.UserId)], cancellationToken)).ToDictionary(c => c.UserId);

        return TypedResults.Ok(trainers
            .Select(t =>
            {
                var contact = contacts.GetValueOrDefault(t.UserId);
                var clients = counts.GetValueOrDefault(t.GymUserId);
                return new TrainerResponse(t.GymUserId, contact?.FirstName ?? "", contact?.LastName ?? "", clients, t.MaxSemiPersonalClients, clients < t.MaxSemiPersonalClients);
            })
            .OrderBy(t => t.FirstName, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.LastName, StringComparer.CurrentCultureIgnoreCase)
            .ToList());
    }
}

/// <summary>The trainer rules shared by the card purchase and the desk sale (#37).</summary>
internal static class TrainerChoice
{
    /// <summary>An offer with a semi-personal service needs a trainer.</summary>
    public static async Task<bool> NeedsTrainerAsync(BillingDbContext db, Plan plan, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var serviceIds = plan.Entitlements.Select(e => e.ServiceId).ToList();
        if (serviceIds.Count == 0)
        {
            serviceIds = await db.Set<PlanEntitlement>().Where(e => e.PlanId == plan.Id).Select(e => e.ServiceId).ToListAsync(cancellationToken);
        }

        return await db.Services.AnyAsync(s => serviceIds.Contains(s.Id) && s.Kind == ServiceKind.SemiPersonal, cancellationToken);
    }

    /// <summary>
    /// Checks the chosen trainer for a plan starting at <paramref name="startsAt"/>: required for semi-personal offers
    /// (and dropped for others), an active trainer here, with room that day. Call inside a transaction: it takes a lock
    /// per trainer until commit, so two purchases can't both take the last place.
    /// </summary>
    public static async Task<(Guid? Trainer, Error? Error, string? Field)> CheckAsync(
        BillingDbContext db, ITenancyApi tenancy, Guid gymId, Plan plan, Guid? trainerGymUserId, DateTimeOffset startsAt, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (!await NeedsTrainerAsync(db, plan, cancellationToken))
        {
            return (null, null, null);
        }

        if (trainerGymUserId is not { } trainerId)
        {
            return (null, null, "trainerGymUserId");
        }

        var trainer = (await tenancy.GetTrainersAsync(gymId, cancellationToken)).FirstOrDefault(t => t.GymUserId == trainerId);
        if (trainer is null)
        {
            return (null, null, "trainerGymUserId");
        }

        // A transaction-scoped advisory lock on this trainer: the next purchase for them waits until this one commits.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({trainerId.ToString()}, 0))", cancellationToken);
        var zone = await ZoneAsync(tenancy, gymId, cancellationToken);
        var counts = await LoadAsync(db, GymTime.Today(startsAt, zone), zone, now, cancellationToken);
        return counts.GetValueOrDefault(trainerId) >= trainer.MaxSemiPersonalClients ? (null, BillingErrors.TrainerFull, null) : (trainerId, null, null);
    }

    /// <summary>Semi-personal members per trainer on a local day.</summary>
    public static async Task<Dictionary<Guid, int>> LoadAsync(BillingDbContext db, DateOnly day, TimeZoneInfo zone, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var dayStart = GymTime.LocalMidnight(day, zone);
        var dayEnd = GymTime.LocalMidnight(day.AddDays(1), zone);
        var assignments = await db.TrainerAssignments.AsNoTracking()
            .Where(a => a.Type == TrainerAssignmentType.SemiPersonal && a.StartsAt < dayEnd && (a.EndsAt == null || a.EndsAt > dayStart))
            .ToListAsync(cancellationToken);
        var planIds = assignments.Select(a => a.MemberPlanId).OfType<Guid>().ToList();
        var holdsSince = now - TrainerLoad.CheckoutHold;
        var memberPlans = await db.MemberPlans.AsNoTracking()
            .Where(m => planIds.Contains(m.Id) || (m.Status == MemberPlanStatus.Incomplete && m.TrainerGymUserId != null && m.CreatedAt > holdsSince))
            .ToListAsync(cancellationToken);
        var offerIds = memberPlans.Select(m => m.PlanId).Distinct().ToList();
        var offers = await db.Plans.AsNoTracking().Where(p => offerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken);
        return TrainerLoad.Count(assignments, memberPlans.ToDictionary(m => m.Id, m => (m, offers[m.PlanId])), dayStart, dayEnd, now);
    }

    public static async Task<TimeZoneInfo> ZoneAsync(ITenancyApi tenancy, Guid gymId, CancellationToken cancellationToken) =>
        TimeZoneInfo.FindSystemTimeZoneById((await tenancy.GetGymByIdAsync(gymId, cancellationToken))?.DefaultTimeZone ?? "Europe/Skopje");
}
