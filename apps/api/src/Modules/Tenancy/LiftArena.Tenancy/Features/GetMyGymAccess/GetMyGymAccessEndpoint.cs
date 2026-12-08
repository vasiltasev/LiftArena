using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace LiftArena.Tenancy.Features.GetMyGymAccess;

/// <param name="Permissions">What the caller may do here (#25). The apps hide what isn't allowed; the API still checks.</param>
/// <param name="GymReadOnly">Suspended, cancelled or trial ended: the apps show a banner and hide editing (#77).</param>
internal sealed record MyGymAccessResponse(
    Guid GymId, Guid GymUserId, IReadOnlyList<GymRole> Roles, IReadOnlyList<Guid> LocationIds, IReadOnlyList<string> Permissions, bool GymReadOnly);

internal static class GetMyGymAccessEndpoint
{
    /// <summary>
    /// GET /api/v1/gyms/{gymId}/me: the caller's roles, locations and permissions at this gym. The apps use it to choose tabs and to
    /// show the Staff / Member switch. Everything comes from the tenant filter, so no database call here.
    /// </summary>
    public static void Map(RouteGroupBuilder gymGroup) =>
        gymGroup.MapGet("/me", Handle)
            .WithName("GetMyGymAccess")
            .WithSummary("My roles and locations at this gym")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static Ok<MyGymAccessResponse> Handle(ITenantContext tenant) =>
        TypedResults.Ok(new MyGymAccessResponse(
            tenant.GymId!.Value,
            tenant.GymUserId!.Value,
            [.. tenant.Roles.Order()],
            [.. tenant.LocationIds],
            RolePermissions.For(tenant.Roles),
            tenant.GymIsReadOnly));
}
