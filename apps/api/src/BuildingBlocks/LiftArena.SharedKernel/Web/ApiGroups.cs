using Microsoft.AspNetCore.Routing;

namespace LiftArena.SharedKernel.Web;

/// <summary>
/// The API's route groups (docs/api-design.md). The host creates them once with their shared settings
/// (prefix, tags, and later auth, tenant resolution and rate limits); modules add their endpoints to them.
/// </summary>
/// <param name="Gyms">/gyms without a gym ID: creating a gym (there is no tenant yet). Signed-in users only.</param>
/// <param name="Gym">/gyms/{gymId}: everything inside one gym, behind the tenant check.</param>
/// <param name="Invitations">/invitations: the invited person's side (not part of the gym yet; signed in or not).</param>
/// <param name="Webhooks">/webhooks: calls from payment providers, authenticated by their signatures (no user).</param>
public sealed record ApiGroups(
    RouteGroupBuilder Auth,
    RouteGroupBuilder Public,
    RouteGroupBuilder Me,
    RouteGroupBuilder Gyms,
    RouteGroupBuilder Gym,
    RouteGroupBuilder Kiosk,
    RouteGroupBuilder Admin,
    RouteGroupBuilder Invitations,
    RouteGroupBuilder Webhooks);
