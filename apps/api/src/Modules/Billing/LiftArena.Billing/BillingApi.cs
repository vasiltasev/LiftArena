using LiftArena.Billing.Contracts;
using LiftArena.Billing.Domain;
using LiftArena.Billing.Payments;
using LiftArena.Billing.Payments.Stripe;
using LiftArena.Billing.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace LiftArena.Billing;

internal sealed class BillingApi(
    BillingDbContext db, ITenantContext tenant, ITenancyApi tenancy, PlatformSubscriptions platform, IServiceScopeFactory scopes, TimeProvider clock, IServiceProvider services) : IBillingApi
{
    /// <summary>Resolved only when used: without Stripe settings the gateway can't be built (cash still works).</summary>
    private readonly Lazy<IStripeGateway> gateway = new(services.GetRequiredService<IStripeGateway>);

    /// <summary>Called inside the gym's own request (the onboarding checklist), so row-level security already shows its rows.</summary>
    public Task<bool> HasActiveOffersAsync(Guid gymId, CancellationToken cancellationToken) =>
        db.Plans.IgnoreQueryFilters().AnyAsync(p => p.GymId == gymId && p.IsActive, cancellationToken);

    public Task<bool> CardPaymentsReadyAsync(CancellationToken cancellationToken) =>
        db.PaymentAccounts.AnyAsync(a => a.ChargesEnabled, cancellationToken);

    public async Task<IReadOnlyList<ServiceInfo>> GetServicesAsync(CancellationToken cancellationToken) =>
        (await db.Services.AsNoTracking().ToListAsync(cancellationToken))
        .Select(s => new ServiceInfo(s.Id, s.Name, s.Kind.ToString(), s.RequiresBooking, s.IsActive, s.RequiresApproval, s.DurationMinutes))
        .ToList();

    public async Task<IReadOnlyList<ServiceSummary>> GetAccessServicesAsync(CancellationToken cancellationToken) =>
        await db.Services.Where(s => s.Kind == ServiceKind.Access && s.IsActive)
            .OrderBy(s => s.CreatedAt).ThenBy(s => s.Id)
            .Select(s => new ServiceSummary(s.Id, s.Name))
            .ToListAsync(cancellationToken);

    public async Task<UsageDecision> CanUseAsync(Guid gymUserId, Guid serviceId, Guid locationId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var (zone, graceDays) = await ContextAsync(locationId, cancellationToken);
        var plans = await PlansForUsageAsync(db, gymUserId, serviceId, cancellationToken);
        return UsageRules.Decide(plans, serviceId, locationId, at, zone, graceDays);
    }

    public async Task<int?> RemainingAsync(Guid gymUserId, Guid serviceId, Guid locationId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var (zone, graceDays) = await ContextAsync(locationId, cancellationToken);
        var plans = await PlansForUsageAsync(db, gymUserId, serviceId, cancellationToken);
        var decision = UsageRules.Decide(plans, serviceId, locationId, at, zone, graceDays);
        if (!decision.Allowed)
        {
            return 0;
        }

        var chosen = plans.Single(p => p.MemberPlan.Id == decision.MemberPlanId);
        var entitlement = chosen.Plan.Entitlements.Single(e => e.ServiceId == serviceId);
        return UsageRules.AllowanceOf(entitlement, chosen.Usages, at, zone).Remaining;
    }

    public async Task<UsageDecision> RecordUsageAsync(
        Guid gymUserId, Guid serviceId, Guid locationId, DateTimeOffset at, string referenceType, Guid referenceId, CancellationToken cancellationToken)
    {
        var (zone, graceDays) = await ContextAsync(locationId, cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Lock this person's plans until commit: a second scan at the same moment waits here, then sees this use.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM billing.member_plans WHERE gym_user_id = {gymUserId} FOR UPDATE", cancellationToken);

        var already = await db.Usages.FirstOrDefaultAsync(
            u => u.ServiceId == serviceId && u.ReferenceType == referenceType && u.ReferenceId == referenceId && u.Delta < 0, cancellationToken);
        if (already is not null)
        {
            return UsageDecision.Allow(already.MemberPlanId); // a retry of the same scan or booking
        }

        var plans = await PlansForUsageAsync(db, gymUserId, serviceId, cancellationToken);
        var decision = UsageRules.Decide(plans, serviceId, locationId, at, zone, graceDays);
        if (decision.Allowed)
        {
            var chosen = plans.Single(p => p.MemberPlan.Id == decision.MemberPlanId);
            var entitlement = chosen.Plan.Entitlements.Single(e => e.ServiceId == serviceId);
            if (entitlement.AllowanceType != AllowanceType.Unlimited)
            {
                var left = UsageRules.AllowanceOf(entitlement, chosen.Usages, at, zone).Remaining - 1; // this use isn't in the loaded ledger yet
                db.Usages.Add(EntitlementUsage.Use(tenant.GymId!.Value, chosen.MemberPlan.Id, serviceId, referenceType, referenceId, at));
                await db.SaveChangesAsync(cancellationToken);
                decision = decision with { Remaining = left };
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return decision;
    }

    public async Task RefundUsageAsync(Guid memberPlanId, Guid serviceId, string referenceType, Guid referenceId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var entries = await db.Usages.Where(u => u.MemberPlanId == memberPlanId && u.ServiceId == serviceId && u.ReferenceType == referenceType && u.ReferenceId == referenceId)
            .Select(u => u.Delta).ToListAsync(cancellationToken);
        if (!entries.Contains(-1) || entries.Contains(+1))
        {
            return; // never recorded (unlimited plan), or refunded already
        }

        db.Usages.Add(EntitlementUsage.Refund(tenant.GymId!.Value, memberPlanId, serviceId, referenceType, referenceId, at));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // refunded at the same moment by another request: once is enough
        }
    }

    /// <summary>A person's plans that include the service, with their offers and the ledger entries for that service.</summary>
    internal static async Task<List<PlanForUsage>> PlansForUsageAsync(BillingDbContext db, Guid gymUserId, Guid serviceId, CancellationToken cancellationToken)
    {
        var memberPlans = await db.MemberPlans.Where(m => m.GymUserId == gymUserId).ToListAsync(cancellationToken);
        var planIds = memberPlans.Select(m => m.PlanId).Distinct().ToList();
        var offers = await db.Plans.Include(p => p.Entitlements).Include(p => p.Locations)
            .Where(p => planIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken);
        var memberPlanIds = memberPlans.Select(m => m.Id).ToList();
        var usages = await db.Usages.Where(u => memberPlanIds.Contains(u.MemberPlanId) && u.ServiceId == serviceId).ToListAsync(cancellationToken);

        return [.. memberPlans
            .Where(m => offers[m.PlanId].Entitlements.Any(e => e.ServiceId == serviceId))
            .Select(m => new PlanForUsage(m, offers[m.PlanId], [.. usages.Where(u => u.MemberPlanId == m.Id)]))];
    }

    private async Task<(TimeZoneInfo Zone, int GraceDays)> ContextAsync(Guid locationId, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId ?? throw new InvalidOperationException("CanUse runs inside a gym (tenant) context.");
        var zoneId = await tenancy.GetLocationTimeZoneAsync(gymId, locationId, cancellationToken) ?? "Europe/Skopje";
        var graceDays = await tenancy.GetPaymentGracePeriodDaysAsync(gymId, cancellationToken);
        return (TimeZoneInfo.FindSystemTimeZoneById(zoneId), graceDays);
    }

    public async Task RunDailyNoticesAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        foreach (var gym in await tenancy.GetAllGymsAsync(cancellationToken))
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym.Id);
            var gymDb = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
            var graceDays = await tenancy.GetPaymentGracePeriodDaysAsync(gym.Id, cancellationToken);
            var soon = now.AddDays(3);
            var plans = await (
                from m in gymDb.MemberPlans
                join p in gymDb.Plans on m.PlanId equals p.Id
                where (m.Status == MemberPlanStatus.Active && m.Provider == PaymentProviderKind.Manual && !m.CancelAtPeriodEnd
                        && m.CurrentPeriodEnd > now && m.CurrentPeriodEnd <= soon && m.ExpiryNoticeFor != m.CurrentPeriodEnd)
                    || (m.Status == MemberPlanStatus.PastDue && m.PastDueSince != null)
                select new { Plan = m, p.Name }).ToListAsync(cancellationToken);
            foreach (var item in plans)
            {
                if (item.Plan.Status == MemberPlanStatus.Active)
                {
                    item.Plan.NoticeExpiry(item.Name, now); // a desk plan runs out soon: renew at the desk (#167)
                }
                else if (item.Plan.PastDueSince!.Value.AddDays(graceDays) is var graceEnds && graceEnds > now && graceEnds <= now.AddDays(1) && item.Plan.GraceNoticeFor != graceEnds)
                {
                    item.Plan.NoticeGraceEnding(item.Name, graceEnds, now);
                }
            }

            await gymDb.SaveChangesAsync(cancellationToken);
        }
    }

    public Task<PlatformLimits> GetPlatformLimitsAsync(Guid gymId, CancellationToken cancellationToken) => platform.LimitsAsync(gymId, cancellationToken);

    public async Task<CardChargeResult> ChargeSavedCardAsync(
        Guid gymUserId, long amount, string currency, string description, string idempotencyKey, CancellationToken cancellationToken)
    {
        var account = await db.PaymentAccounts.FirstOrDefaultAsync(cancellationToken);
        if (!services.GetRequiredService<IOptions<StripeOptions>>().Value.IsConfigured || account is not { ChargesEnabled: true })
        {
            return new CardChargeResult(CardChargeOutcome.CardPaymentsUnavailable);
        }

        if (await db.StripeCustomers.FirstOrDefaultAsync(c => c.GymUserId == gymUserId, cancellationToken) is not { } customer)
        {
            return new CardChargeResult(CardChargeOutcome.NoSavedCard); // never paid by card here
        }

        var metadata = new Dictionary<string, string>
        {
            [StripeMetadata.GymId] = account.GymId.ToString(),
            [StripeMetadata.GymUserId] = gymUserId.ToString(),
            [StripeMetadata.Purchase] = "desk_sale", // not "one_time": payment_intent.succeeded leaves it to the sale
        };
        var charge = await gateway.Value.ChargeSavedCardAsync(account.StripeAccountRef, customer.CustomerRef, amount, currency, description, metadata, idempotencyKey, cancellationToken);
        return charge switch
        {
            null => new CardChargeResult(CardChargeOutcome.NoSavedCard),
            { Charged: true } => new CardChargeResult(CardChargeOutcome.Charged, charge.IntentRef),
            _ => new CardChargeResult(CardChargeOutcome.Declined),
        };
    }

    public async Task RefundSavedCardChargeAsync(string chargeRef, long amount, string idempotencyKey, CancellationToken cancellationToken)
    {
        var account = await db.PaymentAccounts.FirstAsync(cancellationToken);
        await gateway.Value.RefundAsync(account.StripeAccountRef, null, chargeRef, amount, idempotencyKey, cancellationToken);
    }

    public async Task<BillingDayStats> GetDayStatsAsync(DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken)
    {
        var lastMoment = end.AddTicks(-1);
        var plans = await db.Plans.AsNoTracking().Include(p => p.Entitlements).ToDictionaryAsync(p => p.Id, cancellationToken);
        var serviceKinds = await db.Services.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Kind, cancellationToken);
        var memberPlans = await db.MemberPlans.AsNoTracking()
            .Where(m => m.Status != MemberPlanStatus.Incomplete && m.StartedAt < end).ToListAsync(cancellationToken);
        var running = memberPlans
            .Where(m => m.EffectiveStatus(lastMoment) is MemberPlanStatus.Active or MemberPlanStatus.PastDue or MemberPlanStatus.Frozen).ToList();

        // MRR counts recurring plans only: monthly at their price, yearly at a twelfth (CLAUDE.md, owner analytics).
        var mrr = running.Where(m => plans.TryGetValue(m.PlanId, out var p) && p.BillingType == BillingType.Recurring)
            .Sum(m => plans[m.PlanId].Interval == BillingInterval.Year ? m.Price.Amount / 12 : m.Price.Amount);

        var payments = await db.Payments.AsNoTracking()
            .Where(p => p.PaidAt >= start && p.PaidAt < end && p.Status != PaymentStatus.Failed).ToListAsync(cancellationToken);
        var refunds = await (from r in db.Refunds.AsNoTracking()
                             join p in db.Payments.AsNoTracking() on r.PaymentId equals p.Id
                             where r.CreatedAt >= start && r.CreatedAt < end
                             select new { p.MemberPlanId, p.Method, r.Amount }).ToListAsync(cancellationToken);
        var planOf = memberPlans.ToDictionary(m => m.Id, m => m.PlanId);
        var currency = payments.Select(p => p.Amount.Currency).FirstOrDefault() ?? running.Select(m => m.Price.Currency).FirstOrDefault() ?? "MKD";

        string Offer(Guid? memberPlan) => memberPlan is { } id && planOf.TryGetValue(id, out var plan) && plans.TryGetValue(plan, out var p) ? p.Name : "—";
        string Mode(Guid? memberPlan)
        {
            if (memberPlan is not { } id || !planOf.TryGetValue(id, out var plan) || !plans.TryGetValue(plan, out var p))
            {
                return "Solo";
            }

            var kinds = p.Entitlements.Select(e => serviceKinds.GetValueOrDefault(e.ServiceId)).ToList();
            return kinds.Contains(ServiceKind.SemiPersonal) ? "SemiPersonal" : kinds.Contains(ServiceKind.Appointment) ? "Personal" : "Solo";
        }

        Dictionary<string, long> By(Func<Guid?, PaymentMethod, string> key) =>
            payments.Select(p => (Key: key(p.MemberPlanId, p.Method), p.Amount.Amount))
                .Concat(refunds.Select(r => (Key: key(r.MemberPlanId, r.Method), Amount: -r.Amount.Amount)))
                .GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        return new BillingDayStats(
            running.Select(m => m.GymUserId).Distinct().Count(),
            memberPlans.Count(m => m.CancelledAt >= start && m.CancelledAt < end),
            mrr,
            payments.Sum(p => p.Amount.Amount) - refunds.Sum(r => r.Amount.Amount),
            currency,
            By((plan, _) => Offer(plan)),
            By((_, method) => method.ToString()),
            By((plan, _) => Mode(plan)));
    }

    public async Task<IReadOnlyList<Guid>> NarrowAudienceAsync(IReadOnlyCollection<Guid> gymUserIds, BillingAudience filter, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var people = gymUserIds.ToHashSet();
        if (filter.IsEmpty || people.Count == 0)
        {
            return [.. people];
        }

        var ids = people.ToList();
        var plans = await db.MemberPlans.AsNoTracking()
            .Where(m => ids.Contains(m.GymUserId) && m.Status != MemberPlanStatus.Incomplete).ToListAsync(cancellationToken);
        var byPerson = plans.GroupBy(m => m.GymUserId).ToDictionary(g => g.Key, g => g.ToList());
        static bool Running(MemberPlanStatus? s) => s is MemberPlanStatus.Active or MemberPlanStatus.PastDue or MemberPlanStatus.Frozen;

        if (filter.Statuses is { Count: > 0 } statuses)
        {
            var expiredSince = now.AddDays(-(filter.ExpiredWithinDays ?? 30));
            people.RemoveWhere(person =>
            {
                var mine = byPerson.GetValueOrDefault(person) ?? [];
                var effective = mine.Select(m => m.EffectiveStatus(now)).ToList();
                return !statuses.Any(status => status switch
                {
                    "Active" => effective.Contains(MemberPlanStatus.Active),
                    "Frozen" => effective.Contains(MemberPlanStatus.Frozen),
                    "Overdue" => effective.Contains(MemberPlanStatus.PastDue),
                    "Expired" => mine.Count > 0 && !effective.Any(Running) && mine.Max(m => m.CurrentPeriodEnd) >= expiredSince,
                    "Never" => mine.Count == 0,
                    _ => false,
                });
            });
        }

        if (filter.OfferIds is { Count: > 0 } offers)
        {
            people.RemoveWhere(person => !(byPerson.GetValueOrDefault(person) ?? []).Any(m => offers.Contains(m.PlanId) && Running(m.EffectiveStatus(now))));
        }

        if (filter.ServiceIds is { Count: > 0 } services)
        {
            var since = filter.UsedSince ?? now.AddDays(-30);
            var serviceList = services.ToList();
            var used = await (
                    from u in db.Usages.AsNoTracking()
                    join m in db.MemberPlans.AsNoTracking() on u.MemberPlanId equals m.Id
                    where ids.Contains(m.GymUserId) && serviceList.Contains(u.ServiceId) && u.Delta < 0 && u.CreatedAt >= since
                    select m.GymUserId)
                .Distinct().ToListAsync(cancellationToken);
            people.IntersectWith(used);
        }

        if (filter.TrainerGymUserIds is { Count: > 0 } trainers)
        {
            var training = new HashSet<Guid>();
            foreach (var person in people)
            {
                foreach (var trainer in trainers)
                {
                    if (await GetTrainingWithAsync(trainer, person, now, cancellationToken) is not null)
                    {
                        training.Add(person);
                        break;
                    }
                }
            }

            people.IntersectWith(training);
        }

        return [.. people];
    }

    public async Task<string?> GetTrainingWithAsync(Guid trainerGymUserId, Guid memberGymUserId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var assignments = await db.TrainerAssignments.AsNoTracking()
            .Where(a => a.TrainerGymUserId == trainerGymUserId && a.MemberGymUserId == memberGymUserId && a.StartsAt <= at && (a.EndsAt == null || a.EndsAt > at))
            .ToListAsync(cancellationToken);
        var planIds = assignments.Where(a => a.MemberPlanId is not null).Select(a => a.MemberPlanId!.Value).ToList();
        var running = (await db.MemberPlans.AsNoTracking().Where(m => planIds.Contains(m.Id)).ToListAsync(cancellationToken))
            .Where(m => m.IsRunning(at)).Select(m => m.Id).ToHashSet();
        return assignments
            .Where(a => a.MemberPlanId is not { } plan || running.Contains(plan)) // a semi-personal plan that ran out ends it
            .OrderByDescending(a => a.StartsAt)
            .Select(a => a.Type.ToString())
            .FirstOrDefault();
    }
}
