using LiftArena.SharedKernel.Authorization;
using LiftArena.Identity.Domain;
using LiftArena.Identity.Persistence;
using LiftArena.Identity.Tokens;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Identity.Features;

internal sealed record SessionResponse(Guid Id, string DeviceName, DateTimeOffset CreatedAt, DateTimeOffset LastUsedAt, bool Current);

/// <summary>"My devices": active sessions of the signed-in user, and logging one out.</summary>
internal static class MySessionsEndpoints
{
    public static void Map(RouteGroupBuilder me)
    {
        me.MapGet("/sessions", ListAsync)
            .WithName("GetMySessions").RefuseInDemo()
            .WithSummary("My logged-in devices")
            .RequireAuthorization();

        me.MapDelete("/sessions/{id:guid}", RevokeAsync)
            .WithName("RevokeMySession").RefuseInDemo()
            .WithSummary("Log out one of my devices")
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Ok<List<SessionResponse>>> ListAsync(
        ICurrentUser currentUser, HttpContext http, IdentityModuleDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var current = CurrentSession(http);
        var sessions = await db.Sessions.AsNoTracking()
            .Where(s => s.UserId == currentUser.UserId && s.EndedAt == null && s.ExpiresAt > now)
            .OrderByDescending(s => s.LastUsedAt)
            .Select(s => new SessionResponse(s.Id, s.DeviceName, s.CreatedAt, s.LastUsedAt, s.Id == current))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(sessions);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> RevokeAsync(
        Guid id, ICurrentUser currentUser, IdentityModuleDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        // Someone else's session answers 404 too: never confirm that an ID exists.
        var session = await db.Sessions.FirstOrDefaultAsync(s => s.Id == id && s.UserId == currentUser.UserId, cancellationToken);
        if (session is null)
        {
            return IdentityErrors.SessionNotFound.ToProblem();
        }

        session.End(SessionEndReason.RevokedByUser, clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static Guid? CurrentSession(HttpContext http) =>
        Guid.TryParse(http.User.FindFirst(AccessTokens.SessionClaim)?.Value, out var id) ? id : null;
}
