using Microsoft.AspNetCore.Routing;

namespace LiftArena.SharedKernel.Web;

/// <summary>
/// The API's route groups (docs/api-design.md). The host creates them once with their shared settings
/// (prefix, tags, and later auth, tenant resolution and rate limits); modules add their endpoints to them.
/// </summary>
public sealed record ApiGroups(
    RouteGroupBuilder Auth,
    RouteGroupBuilder Public,
    RouteGroupBuilder Me,
    RouteGroupBuilder Gym,
    RouteGroupBuilder Kiosk,
    RouteGroupBuilder Admin);
