using LiftArena.Notifications.Domain;
using LiftArena.Notifications.Persistence;
using LiftArena.SharedKernel.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Notifications.InApp;

internal sealed record NotificationResponse(Guid Id, Guid GymId, string Type, NotificationCategory Category, string Title, string Body, string? Link, DateTimeOffset CreatedAt, bool Read)
{
    public static NotificationResponse From(Notification n) => new(n.Id, n.TenantGymId, n.Type, n.Category, n.Title, n.Body, n.Link, n.CreatedAt, n.ReadAt is not null);
}

internal sealed record NotificationPage(IReadOnlyList<NotificationResponse> Items, Guid? NextCursor);

internal sealed record UnreadCountResponse(int Count);

/// <summary>
/// The signed-in person's inbox across gyms (#164, api-design "Notifications"): newest first with a cursor (UUID v7
/// ids grow with time), optionally one gym; unread count; read one or all. Only one's own rows, ever.
/// </summary>
internal static class NotificationEndpoints
{
    public static void Map(RouteGroupBuilder me)
    {
        me.MapGet("/notifications", ListAsync).WithName("GetMyNotifications").WithTags("Notifications")
            .WithSummary("My notifications, newest first (cursor), optionally for one gym");
        me.MapGet("/notifications/unread-count", UnreadAsync).WithName("GetMyUnreadCount").WithTags("Notifications")
            .WithSummary("How many of my notifications are unread (optionally for one gym)");
        me.MapPost("/notifications/{id:guid}/read", ReadAsync).WithName("ReadNotification").WithTags("Notifications")
            .WithSummary("Mark one of my notifications read").ProducesProblem(StatusCodes.Status404NotFound);
        me.MapPost("/notifications/read-all", ReadAllAsync).WithName("ReadAllNotifications").WithTags("Notifications")
            .WithSummary("Mark all my notifications read (optionally for one gym)");
    }

    private static async Task<Ok<NotificationPage>> ListAsync(
        Guid? gymId, Guid? cursor, int? limit, ICurrentUser user, NotificationsDbContext db, CancellationToken cancellationToken)
    {
        var take = Math.Clamp(limit ?? 30, 1, 100);
        var rows = await Mine(db, user, gymId).Where(n => cursor == null || n.Id.CompareTo(cursor.Value) < 0)
            .OrderByDescending(n => n.Id).Take(take + 1).ToListAsync(cancellationToken);
        var more = rows.Count > take;
        var page = rows.Take(take).Select(NotificationResponse.From).ToList();
        return TypedResults.Ok(new NotificationPage(page, more ? page[^1].Id : null));
    }

    private static async Task<Ok<UnreadCountResponse>> UnreadAsync(Guid? gymId, ICurrentUser user, NotificationsDbContext db, CancellationToken cancellationToken) =>
        TypedResults.Ok(new UnreadCountResponse(await Mine(db, user, gymId).CountAsync(n => n.ReadAt == null, cancellationToken)));

    private static async Task<Results<NoContent, ProblemHttpResult>> ReadAsync(
        Guid id, ICurrentUser user, NotificationsDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await Mine(db, user, null).FirstOrDefaultAsync(n => n.Id == id, cancellationToken) is not { } notification)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such notification.",
                extensions: new Dictionary<string, object?> { ["code"] = "notifications.not_found" });
        }

        notification.MarkRead(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> ReadAllAsync(Guid? gymId, ICurrentUser user, NotificationsDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await Mine(db, user, gymId).Where(n => n.ReadAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(n => n.ReadAt, now).SetProperty(n => n.UpdatedAt, now), cancellationToken);
        return TypedResults.NoContent();
    }

    private static IQueryable<Notification> Mine(NotificationsDbContext db, ICurrentUser user, Guid? gymId)
    {
        var me = user.UserId ?? Guid.Empty;
        return db.Notifications.Where(n => n.UserId == me && (gymId == null || n.TenantGymId == gymId));
    }
}
