using LiftArena.Analytics.Contracts;
using LiftArena.Analytics.Domain;
using LiftArena.Analytics.Persistence;
using LiftArena.Billing.Contracts;
using LiftArena.CheckIn.Contracts;
using LiftArena.Identity.Contracts;
using LiftArena.Sales.Contracts;
using LiftArena.Scheduling.Contracts;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.Analytics.Features;

/// <summary>
/// Fills the read model for one gym and one local day (#189): asks each module for its numbers through its contract,
/// then replaces that day's rows in one transaction. Rebuilding the same day again gives the same rows (idempotent).
/// Runs with the gym selected, so every module's query filters and row-level security apply.
/// </summary>
internal sealed class StatsBuilder(
    AnalyticsDbContext db, ITenancyApi tenancy, IBillingApi billing, ICheckInApi checkIn, ISchedulingApi scheduling, ISalesApi sales, IIdentityApi identity)
{
    public async Task RebuildAsync(Guid gymId, DateOnly date, CancellationToken cancellationToken)
    {
        var gym = await tenancy.GetGymByIdAsync(gymId, cancellationToken) ?? throw new InvalidOperationException($"No gym {gymId}.");
        var zone = TimeZoneInfo.FindSystemTimeZoneById(gym.DefaultTimeZone);
        var start = Midnight(date, zone);
        var end = Midnight(date.AddDays(1), zone);

        var money = await billing.GetDayStatsAsync(start, end, cancellationToken);
        var newMembers = await tenancy.CountNewMembersAsync(start, end, cancellationToken);
        var hourly = await checkIn.GetHourlyCheckInsAsync(start, end, gym.DefaultTimeZone, cancellationToken);
        var classes = await scheduling.GetDayStatsAsync(start, end, cancellationToken);
        var products = await sales.GetDayRevenueAsync(start, end, cancellationToken);
        var currency = money.Currency;
        Money M(long amount) => new(amount, currency);

        var locations = hourly.Select(h => h.LocationId).Concat(classes.Locations.Select(l => l.LocationId)).Concat(products.Select(p => p.LocationId)).Distinct().ToList();
        var rows = locations.Select(location =>
        {
            var c = classes.Locations.FirstOrDefault(l => l.LocationId == location);
            return new DailyGymStats
            {
                GymId = gymId, LocationId = location, Date = date, Mrr = M(0), Revenue = M(0),
                ProductRevenue = M(products.Where(p => p.LocationId == location).Sum(p => p.Amount)),
                CheckIns = hourly.Where(h => h.LocationId == location).Sum(h => h.Count),
                ClassBookings = c?.Bookings ?? 0, ClassCapacity = c?.Capacity ?? 0, NoShows = c?.NoShows ?? 0, Appointments = c?.Appointments ?? 0,
            };
        }).ToList();
        rows.Add(new DailyGymStats
        {
            GymId = gymId, LocationId = null, Date = date,
            ActiveMembers = money.ActiveMembers, NewMembers = newMembers, Cancellations = money.Cancellations,
            Mrr = M(money.Mrr), Revenue = M(money.Revenue), ProductRevenue = M(products.Sum(p => p.Amount)),
            CheckIns = rows.Sum(r => r.CheckIns), ClassBookings = rows.Sum(r => r.ClassBookings), ClassCapacity = rows.Sum(r => r.ClassCapacity),
            NoShows = rows.Sum(r => r.NoShows), Appointments = rows.Sum(r => r.Appointments),
        });

        var trainerNames = await NamesAsync(gymId, [.. classes.Trainers.Select(t => t.TrainerGymUserId)], cancellationToken);
        var breakdowns = money.RevenueByOffer.Select(x => Row("Offer", x.Key, x.Value))
            .Concat(money.RevenueByMethod.Select(x => Row("Method", x.Key, x.Value)))
            .Concat(money.RevenueByMode.Select(x => Row("Mode", x.Key, x.Value)))
            .Concat(classes.ClassTypes.Select(t => Row("ClassType", t.Name, t.Bookings, t.Capacity)))
            .Concat(classes.Trainers.Select(t => Row("Trainer", trainerNames.GetValueOrDefault(t.TrainerGymUserId, ""), t.Classes, t.AppointmentMinutes)))
            .ToList();
        DailyBreakdown Row(string kind, string label, long value, long extra = 0) =>
            new() { GymId = gymId, Date = date, Kind = kind, Label = label, Value = value, Extra = extra };

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Daily.Where(d => d.Date == date).ExecuteDeleteAsync(cancellationToken);
        await db.Hourly.Where(h => h.Date == date).ExecuteDeleteAsync(cancellationToken);
        await db.Breakdowns.Where(b => b.Date == date).ExecuteDeleteAsync(cancellationToken);
        db.Daily.AddRange(rows);
        db.Hourly.AddRange(hourly.Select(h => new HourlyAttendance { GymId = gymId, LocationId = h.LocationId, Date = date, Hour = h.Hour, CheckIns = h.Count }));
        db.Breakdowns.AddRange(breakdowns);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>The gym's local midnight as an instant.</summary>
    public static DateTimeOffset Midnight(DateOnly date, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(Guid gymId, List<Guid> gymUserIds, CancellationToken cancellationToken)
    {
        if (gymUserIds.Count == 0)
        {
            return [];
        }

        var people = await tenancy.GetGymUsersAsync(gymId, gymUserIds, cancellationToken);
        var contacts = (await identity.GetContactsAsync([.. people.Select(p => p.UserId)], cancellationToken)).ToDictionary(c => c.UserId);
        return people.Where(p => contacts.ContainsKey(p.UserId)).ToDictionary(p => p.Id, p => $"{contacts[p.UserId].FirstName} {contacts[p.UserId].LastName}".Trim());
    }
}

/// <summary>The hourly job: today and yesterday for every gym, each in its own scope with the gym selected.</summary>
internal sealed class AnalyticsApi(ITenancyApi tenancy, IServiceScopeFactory scopes, TimeProvider clock) : IAnalyticsApi
{
    public async Task RefreshAllAsync(CancellationToken cancellationToken)
    {
        foreach (var gym in await tenancy.GetAllGymsAsync(cancellationToken))
        {
            await RebuildAsync(gym.Id, 2, cancellationToken);
        }
    }

    /// <summary>The last <paramref name="days"/> local days of one gym (also the backfill for history).</summary>
    public async Task RebuildAsync(Guid gymId, int days, CancellationToken cancellationToken)
    {
        var summary = await tenancy.GetGymByIdAsync(gymId, cancellationToken);
        if (summary is null)
        {
            return;
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(summary.DefaultTimeZone)).DateTime);
        for (var i = 0; i < days; i++)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
            await scope.ServiceProvider.GetRequiredService<StatsBuilder>().RebuildAsync(gymId, today.AddDays(-i), cancellationToken);
        }
    }
}
