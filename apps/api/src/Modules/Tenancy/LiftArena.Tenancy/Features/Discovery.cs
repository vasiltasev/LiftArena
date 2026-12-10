using LiftArena.SharedKernel.Storage;
using LiftArena.Tenancy.Contracts;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Tenancy.Features;

internal sealed record GymListItem(Guid Id, string Slug, string Name, string? Tagline, Uri? LogoUrl, IReadOnlyList<string> Cities);

internal sealed record GymSearchResponse(IReadOnlyList<GymListItem> Items, int Page, int PageSize, int TotalCount);

/// <summary>
/// Finding a gym in the app (#27): by name or city. Only gyms that are operating (trial running or paid) and have an
/// open location, so half-set-up and test gyms don't show. Reads locations and logos across gyms through their
/// "public read" policies (data that is on every public page anyway); the tenant query filter is skipped on purpose.
/// </summary>
internal static class DiscoveryEndpoint
{
    private const int PageSize = 20;

    public static void Map(RouteGroupBuilder publicGroup) =>
        publicGroup.MapGet("/gyms", SearchAsync).WithName("SearchGyms").WithSummary("Find gyms by name or city");

    /// <summary>Optional query parameters bind by name: ?search=iron&amp;city=skopje&amp;page=2.</summary>
    private static async Task<Ok<GymSearchResponse>> SearchAsync(
        TenancyDbContext db, IFileStorage files, TimeProvider clock, CancellationToken cancellationToken,
        string? search = null, string? city = null, int page = 1)
    {
        var now = clock.GetUtcNow();
        page = Math.Max(1, page);
        var locations = db.Locations.IgnoreQueryFilters().Where(l => l.IsActive);

        // The same rule as Gym.IsOperating, written so Postgres can evaluate it.
        var gyms = db.Gyms.AsNoTracking()
            .Where(g => ((g.Status == GymStatus.Active || g.Status == GymStatus.PastDue) && (g.PaidUntil == null || g.PaidUntil > now))
                || (g.Status == GymStatus.Trial && g.TrialEndsAt > now))
            .Where(g => locations.Any(l => l.GymId == g.Id));

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{Escape(search.Trim())}%";
            gyms = gyms.Where(g => EF.Functions.ILike(g.Name, pattern, "\\") || EF.Functions.ILike(g.Slug, pattern, "\\"));
        }

        if (!string.IsNullOrWhiteSpace(city))
        {
            var pattern = $"%{Escape(city.Trim())}%";
            gyms = gyms.Where(g => locations.Any(l => l.GymId == g.Id && l.City != null && EF.Functions.ILike(l.City, pattern, "\\")));
        }

        var total = await gyms.CountAsync(cancellationToken);
        var pageItems = await gyms.OrderBy(g => g.Name).Skip((page - 1) * PageSize).Take(PageSize)
            .Select(g => new { g.Id, g.Slug, g.Name, g.Tagline })
            .ToListAsync(cancellationToken);

        var ids = pageItems.Select(g => g.Id).ToList();
        var cities = await locations.Where(l => ids.Contains(l.GymId) && l.City != null).Select(l => new { l.GymId, l.City }).ToListAsync(cancellationToken);
        var logos = await db.Brandings.IgnoreQueryFilters().Where(b => ids.Contains(b.GymId) && b.LogoBlob != null)
            .ToDictionaryAsync(b => b.GymId, b => b.LogoBlob!, cancellationToken);

        var items = pageItems.Select(g => new GymListItem(
            g.Id, g.Slug, g.Name, g.Tagline,
            logos.TryGetValue(g.Id, out var logo) ? files.PublicUrl(FileContainers.Branding, logo) : null,
            [.. cities.Where(c => c.GymId == g.Id).Select(c => c.City!).Distinct(StringComparer.CurrentCultureIgnoreCase).Order()])).ToList();

        return TypedResults.Ok(new GymSearchResponse(items, page, PageSize, total));
    }

    /// <summary>"%" and "_" typed by someone searching are letters, not wildcards.</summary>
    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}
