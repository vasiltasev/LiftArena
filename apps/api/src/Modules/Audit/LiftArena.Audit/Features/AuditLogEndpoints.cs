using System.Text.Json;
using LiftArena.Audit.Persistence;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Audit.Features;

/// <param name="GymUserId">The person at this gym (null when only the account is known).</param>
internal sealed record AuditPerson(Guid? GymUserId, string Name);

/// <param name="Before">Changed fields before, as a JSON object (null for something new).</param>
/// <param name="After">Changed fields after, as a JSON object (null for something removed).</param>
internal sealed record AuditEntryResponse(
    Guid Id,
    DateTimeOffset OccurredAt,
    string Action,
    string EntityType,
    Guid? EntityId,
    Guid? LocationId,
    AuditPerson? Actor,
    AuditPerson? Subject,
    JsonElement? Before,
    JsonElement? After,
    string? Reason);

internal sealed record AuditLogPage(IReadOnlyList<AuditEntryResponse> Items, Guid? NextCursor);

/// <summary>
/// The audit log page (#182): newest first, cursor paged, filtered by action, person (who did it) and time.
/// Owners see everything. Managers see entries at their locations, gym-wide entries not marked owner-only, and always
/// their own actions; money and staff-role entries stay with the Owner.
/// </summary>
internal static class AuditLogEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/audit-log", ListAsync).WithName("GetAuditLog").WithTags("Audit")
            .WithSummary("Audited actions, newest first (cursor); Managers see their locations' entries").RequirePermission(Permissions.AuditRead);
    }

    private static async Task<Ok<AuditLogPage>> ListAsync(
        string? action, Guid? actorId, DateTimeOffset? from, DateTimeOffset? to, Guid? cursor, int? limit,
        ITenantContext tenant, AuditDbContext db, ITenancyApi tenancy, IIdentityApi identity, CancellationToken cancellationToken)
    {
        var take = Math.Clamp(limit ?? 50, 1, 100);
        var query = Visible(db.Entries, tenant);

        if (!string.IsNullOrWhiteSpace(action))
        {
            query = query.Where(e => e.Action == action);
        }

        if (actorId is { } actor)
        {
            query = query.Where(e => e.ActorGymUserId == actor);
        }

        if (from is { } start)
        {
            var startUtc = start.ToUniversalTime();
            query = query.Where(e => e.OccurredAt >= startUtc);
        }

        if (to is { } end)
        {
            var endUtc = end.ToUniversalTime();
            query = query.Where(e => e.OccurredAt < endUtc);
        }

        // UUID v7 IDs grow with time: "older than the cursor" = "smaller ID" (as on the check-in feed).
        if (cursor is { } before)
        {
            query = query.Where(e => e.Id.CompareTo(before) < 0);
        }

        var rows = await query.OrderByDescending(e => e.Id).Take(take + 1).ToListAsync(cancellationToken);
        var page = rows.Take(take).ToList();
        var items = await ViewsAsync(tenant.GymId!.Value, page, tenancy, identity, cancellationToken);
        return TypedResults.Ok(new AuditLogPage(items, rows.Count > take ? page[^1].Id : null));
    }

    /// <summary>What the caller may read. The endpoint already requires Audit.Read (Owners and Managers).</summary>
    internal static IQueryable<AuditLogEntry> Visible(IQueryable<AuditLogEntry> entries, ITenantContext tenant)
    {
        if (tenant.Roles.Contains(GymRole.Owner))
        {
            return entries;
        }

        var me = tenant.GymUserId;
        var locations = tenant.LocationIds.ToList();
        return entries.Where(e =>
            e.ActorGymUserId == me
            || (e.LocationId != null && locations.Contains(e.LocationId.Value))
            || (e.LocationId == null && !e.OwnerOnly));
    }

    private static async Task<List<AuditEntryResponse>> ViewsAsync(
        Guid gymId, List<AuditLogEntry> page, ITenancyApi tenancy, IIdentityApi identity, CancellationToken cancellationToken)
    {
        var subjects = page.Where(e => e.SubjectGymUserId is not null).Select(e => e.SubjectGymUserId!.Value).Distinct().ToList();
        var subjectUsers = subjects.Count == 0
            ? new Dictionary<Guid, Guid>()
            : (await tenancy.GetGymUsersAsync(gymId, subjects, cancellationToken)).ToDictionary(g => g.Id, g => g.UserId);

        var userIds = page.Where(e => e.ActorUserId is not null).Select(e => e.ActorUserId!.Value).Concat(subjectUsers.Values).Distinct().ToList();
        var names = userIds.Count == 0
            ? new Dictionary<Guid, string>()
            : (await identity.GetContactsAsync(userIds, cancellationToken)).ToDictionary(c => c.UserId, c => $"{c.FirstName} {c.LastName}".Trim());

        return [.. page.Select(e => new AuditEntryResponse(
            e.Id,
            e.OccurredAt,
            e.Action,
            e.EntityType,
            e.EntityId,
            e.LocationId,
            e.ActorUserId is { } actor ? new AuditPerson(e.ActorGymUserId, names.GetValueOrDefault(actor, "")) : null,
            e.SubjectGymUserId is { } subject
                ? new AuditPerson(subject, subjectUsers.TryGetValue(subject, out var user) ? names.GetValueOrDefault(user, "") : "")
                : null,
            Parse(e.Before),
            Parse(e.After),
            e.Reason))];
    }

    private static JsonElement? Parse(string? json)
    {
        if (json is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
