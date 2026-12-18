using System.Globalization;
using System.Text;
using LiftArena.Analytics.Persistence;
using LiftArena.Billing.Contracts;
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

namespace LiftArena.Analytics.Features;

/// <param name="ChurnPercent">Cancellations in the period ÷ active members at its start (null when nobody was active).</param>
/// <param name="FillRatePercent">Class bookings ÷ class places.</param>
/// <param name="NoShowRatePercent">No-shows ÷ class bookings.</param>
internal sealed record Kpis(
    int ActiveMembers, int NewMembers, int Cancellations, decimal? ChurnPercent, Money Mrr, Money Revenue, Money ProductRevenue, int CheckIns,
    decimal? FillRatePercent, decimal? NoShowRatePercent, int Appointments);

internal sealed record DayPoint(DateOnly Date, int ActiveMembers, Money Mrr, Money Revenue, Money ProductRevenue, int CheckIns);

/// <param name="Level">"Basic" (KPI cards, the last 30 days) or "Full" (everything, full history, CSV): from the gym's LiftArena plan.</param>
internal sealed record OverviewResponse(string Level, DateOnly From, DateOnly To, Kpis Kpis, IReadOnlyList<DayPoint> Days);

internal sealed record HeatCell(int Weekday, int Hour, int CheckIns);

internal sealed record BreakdownRow(string Label, long Value, long Extra);

/// <summary>
/// Owner analytics (#189). Reads only the read model the hourly job fills. The gym's LiftArena plan decides the tier: Basic
/// (Starter) gets the KPI cards for the last 30 days; Full (Pro, Business, trials) gets everything, full history, CSV.
/// A location filter narrows attendance and classes; members and money are gym-wide.
/// </summary>
internal static class AnalyticsEndpoints
{
    public const int BasicDays = 30;

    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/analytics/overview", OverviewAsync).WithName("GetAnalyticsOverview").WithTags("Analytics")
            .WithSummary("KPI cards and daily numbers (format=csv on the full tier)").RequirePermission(Permissions.AnalyticsRead)
            .Produces<OverviewResponse>().ProducesProblem(StatusCodes.Status403Forbidden);
        gym.MapGet("/analytics/heatmap", HeatmapAsync).WithName("GetAnalyticsHeatmap").WithTags("Analytics")
            .WithSummary("Check-ins by weekday and hour (full tier)").RequirePermission(Permissions.AnalyticsRead).ProducesProblem(StatusCodes.Status403Forbidden);
        gym.MapGet("/analytics/breakdown", BreakdownAsync).WithName("GetAnalyticsBreakdown").WithTags("Analytics")
            .WithSummary("Revenue by Offer / Method / Mode, fill by ClassType, Trainer utilization (full tier)").RequirePermission(Permissions.AnalyticsRead)
            .ProducesProblem(StatusCodes.Status403Forbidden);
        gym.MapPost("/analytics/rebuild", RebuildAsync).WithName("RebuildAnalytics").WithTags("Analytics")
            .WithSummary("Recalculate the last N days (backfill; the hourly job keeps today and yesterday fresh)").RequirePermission(Permissions.AnalyticsRead);
    }

    private static async Task<(string Level, DateOnly From, DateOnly To)> RangeAsync(
        DateOnly? from, DateOnly? to, ITenantContext tenant, ITenancyApi tenancy, IBillingApi billing, TimeProvider clock, CancellationToken cancellationToken)
    {
        var gym = (await tenancy.GetGymByIdAsync(tenant.GymId!.Value, cancellationToken))!;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(gym.DefaultTimeZone)).DateTime);
        var level = (await billing.GetPlatformLimitsAsync(gym.Id, cancellationToken)).AnalyticsLevel;
        var end = to is { } t && t < today ? t : today;
        var start = from ?? end.AddDays(-(BasicDays - 1));
        if (level == "Basic" && start < today.AddDays(-(BasicDays - 1)))
        {
            start = today.AddDays(-(BasicDays - 1)); // Starter: the last 30 days only
        }

        return (level, start <= end ? start : end, end);
    }

    private static async Task<IResult> OverviewAsync(
        DateOnly? from, DateOnly? to, Guid? locationId, string? format, ITenantContext tenant, AnalyticsDbContext db, ITenancyApi tenancy, IBillingApi billing,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        var (level, start, end) = await RangeAsync(from, to, tenant, tenancy, billing, clock, cancellationToken);
        if (format == "csv" && level != "Full")
        {
            return AnalyticsErrors.FullTierRequired.ToProblem();
        }

        if (locationId is { } only && !tenant.CanActAt(only))
        {
            return AccessErrors.Forbidden.ToProblem();
        }

        var gymRows = await db.Daily.AsNoTracking().Where(d => d.LocationId == null && d.Date >= start && d.Date <= end).OrderBy(d => d.Date).ToListAsync(cancellationToken);
        var placeRows = locationId is { } location
            ? await db.Daily.AsNoTracking().Where(d => d.LocationId == location && d.Date >= start && d.Date <= end).ToListAsync(cancellationToken)
            : gymRows;
        var currency = gymRows.Select(r => r.Mrr.Currency).FirstOrDefault() ?? "MKD";
        Money M(long amount) => new(amount, currency);

        var first = gymRows.FirstOrDefault();
        var last = gymRows.LastOrDefault();
        var cancellations = gymRows.Sum(r => r.Cancellations);
        var bookings = placeRows.Sum(r => r.ClassBookings);
        var capacity = placeRows.Sum(r => r.ClassCapacity);
        var kpis = new Kpis(
            last?.ActiveMembers ?? 0, gymRows.Sum(r => r.NewMembers), cancellations,
            first is { ActiveMembers: > 0 } ? Math.Round(100m * cancellations / first.ActiveMembers, 1) : null,
            M(last?.Mrr.Amount ?? 0), M(gymRows.Sum(r => r.Revenue.Amount)), M(placeRows.Sum(r => r.ProductRevenue.Amount)),
            placeRows.Sum(r => r.CheckIns),
            capacity > 0 ? Math.Round(100m * bookings / capacity, 1) : null,
            bookings > 0 ? Math.Round(100m * placeRows.Sum(r => r.NoShows) / bookings, 1) : null,
            placeRows.Sum(r => r.Appointments));
        var days = gymRows.Select(r => new DayPoint(
            r.Date, r.ActiveMembers, r.Mrr, r.Revenue,
            locationId is null ? r.ProductRevenue : M(placeRows.Where(p => p.Date == r.Date).Sum(p => p.ProductRevenue.Amount)),
            locationId is null ? r.CheckIns : placeRows.Where(p => p.Date == r.Date).Sum(p => p.CheckIns))).ToList();

        if (format == "csv")
        {
            var csv = new StringBuilder("date,active_members,mrr,revenue,product_revenue,check_ins\n");
            foreach (var d in days)
            {
                csv.Append(CultureInfo.InvariantCulture, $"{d.Date:yyyy-MM-dd},{d.ActiveMembers},{d.Mrr.Amount / 100m},{d.Revenue.Amount / 100m},{d.ProductRevenue.Amount / 100m},{d.CheckIns}\n");
            }

            return TypedResults.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(), "text/csv", $"analytics-{start:yyyy-MM-dd}-{end:yyyy-MM-dd}.csv");
        }

        return TypedResults.Ok(new OverviewResponse(level, start, end, kpis, days));
    }

    private static async Task<Results<Ok<List<HeatCell>>, ProblemHttpResult>> HeatmapAsync(
        DateOnly? from, DateOnly? to, Guid? locationId, ITenantContext tenant, AnalyticsDbContext db, ITenancyApi tenancy, IBillingApi billing, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var (level, start, end) = await RangeAsync(from, to, tenant, tenancy, billing, clock, cancellationToken);
        if (level != "Full")
        {
            return AnalyticsErrors.FullTierRequired.ToProblem();
        }

        var rows = await db.Hourly.AsNoTracking().Where(h => h.Date >= start && h.Date <= end && (locationId == null || h.LocationId == locationId))
            .Select(h => new { h.Date, h.Hour, h.CheckIns }).ToListAsync(cancellationToken);
        return TypedResults.Ok(rows
            .GroupBy(r => (Weekday: ((int)r.Date.DayOfWeek + 6) % 7, r.Hour)) // Monday = 0
            .Select(g => new HeatCell(g.Key.Weekday, g.Key.Hour, g.Sum(r => r.CheckIns)))
            .OrderBy(c => c.Weekday).ThenBy(c => c.Hour).ToList());
    }

    private static async Task<Results<Ok<List<BreakdownRow>>, ProblemHttpResult>> BreakdownAsync(
        string kind, DateOnly? from, DateOnly? to, ITenantContext tenant, AnalyticsDbContext db, ITenancyApi tenancy, IBillingApi billing, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var (level, start, end) = await RangeAsync(from, to, tenant, tenancy, billing, clock, cancellationToken);
        if (level != "Full")
        {
            return AnalyticsErrors.FullTierRequired.ToProblem();
        }

        var rows = await db.Breakdowns.AsNoTracking().Where(b => b.Kind == kind && b.Date >= start && b.Date <= end)
            .GroupBy(b => b.Label).Select(g => new BreakdownRow(g.Key, g.Sum(b => b.Value), g.Sum(b => b.Extra))).ToListAsync(cancellationToken);
        return TypedResults.Ok(rows.OrderByDescending(r => r.Value).ToList());
    }

    private static async Task<NoContent> RebuildAsync(int? days, ITenantContext tenant, AnalyticsApi analytics, CancellationToken cancellationToken)
    {
        await analytics.RebuildAsync(tenant.GymId!.Value, Math.Clamp(days ?? 30, 1, 400), cancellationToken);
        return TypedResults.NoContent();
    }
}

internal static class AnalyticsErrors
{
    public static readonly Error FullTierRequired = Error.Forbidden("analytics.full_tier_required", "This is part of the full analytics (Pro and Business plans).");
}
