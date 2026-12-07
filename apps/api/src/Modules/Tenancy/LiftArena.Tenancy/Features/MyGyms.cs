using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.Tenancy.Features;

internal sealed record MyGymResponse(
    Guid GymId, string Slug, string Name, GymStatus GymStatus, string MyStatus, IReadOnlyList<GymRole> Roles, Guid? HomeLocationId);

/// <summary>
/// Reading a person's own gym presences across gyms. /me routes have no gym selected, so the tenant query filter would
/// show nothing: it is skipped on purpose (IgnoreQueryFilters) and replaced by an explicit "user_id = me". Row-level
/// security still applies: the "own rows" policy lets the database return exactly the caller's rows (ADR 0002).
/// </summary>
internal static class OwnGymUsers
{
    public static IQueryable<GymUser> Of(TenancyDbContext db, Guid userId) =>
        db.GymUsers.IgnoreQueryFilters().Where(g => g.UserId == userId && g.Status != GymUserStatus.Left);
}

internal static class GetMyGymsEndpoint
{
    public static void Map(RouteGroupBuilder me) =>
        me.MapGet("/gyms", HandleAsync)
            .WithName("GetMyGyms")
            .WithSummary("Gyms I belong to, with my roles there")
            .RequireAuthorization();

    private static async Task<Ok<List<MyGymResponse>>> HandleAsync(
        ICurrentUser currentUser, TenancyDbContext db, CancellationToken cancellationToken)
    {
        var gyms = await OwnGymUsers.Of(db, currentUser.UserId!.Value)
            .AsNoTracking()
            .Include(g => g.Roles)
            .Join(db.Gyms, gymUser => gymUser.GymId, gym => gym.Id, (gymUser, gym) => new { gymUser, gym })
            .OrderBy(x => x.gym.Name)
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(gyms
            .Select(x => new MyGymResponse(
                x.gym.Id, x.gym.Slug, x.gym.Name, x.gym.Status, x.gymUser.Status.ToString(),
                x.gymUser.Roles.Select(r => r.Role).OrderBy(r => r).ToList(), x.gymUser.HomeLocationId))
            .ToList());
    }
}

/// <summary>Account deleted: leave every gym and drop staff notes about the person (their personal data at the gym).</summary>
internal sealed class LeaveGymsOfDeletedUser(TenancyDbContext db, TenantContext tenant, IServiceScopeFactory scopes)
    : IDomainEventHandler<UserDeleted>
{
    public async Task HandleAsync(UserDeleted domainEvent, CancellationToken cancellationToken)
    {
        // Background work has no signed-in user: act as the deleted person to read their own rows.
        tenant.ActAs(domainEvent.UserId);
        var gymIds = await OwnGymUsers.Of(db, domainEvent.UserId).Select(g => g.GymId).ToListAsync(cancellationToken);

        // Writes stay gym-scoped (tenant isolation): one scope per gym, with that gym selected.
        foreach (var gymId in gymIds)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
            var gymDb = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
            var gymUser = await gymDb.GymUsers.SingleAsync(g => g.UserId == domainEvent.UserId, cancellationToken);
            gymUser.LeaveBecauseAccountDeleted();
            await gymDb.SaveChangesAsync(cancellationToken);
        }
    }
}
