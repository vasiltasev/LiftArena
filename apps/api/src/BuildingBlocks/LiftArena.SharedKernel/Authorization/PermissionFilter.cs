using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.SharedKernel.Authorization;

public static class AccessErrors
{
    /// <summary>
    /// A member of this gym asking for something their roles don't allow. 403 (not 404): they may know the gym exists.
    /// Outsiders never get this far; the tenant filter answers 404 for them.
    /// </summary>
    public static readonly Error Forbidden = Error.Forbidden("common.forbidden", "You don't have permission to do that.");
}

/// <summary>
/// Checks a permission against the caller's roles at the gym. An endpoint filter, not an ASP.NET authorization policy:
/// roles are per gym and known only after the tenant filter has run (also an endpoint filter). Filters on the route
/// group wrap the endpoint's own filters, so the tenant is always resolved before this runs.
/// </summary>
internal sealed class PermissionFilter(string permission) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var tenant = context.HttpContext.RequestServices.GetRequiredService<ITenantContext>();
        if (tenant.GymId is null)
        {
            // Misconfiguration (endpoint outside the gym group): fail closed.
            throw new InvalidOperationException($"RequirePermission({permission}) used on an endpoint without a resolved gym.");
        }

        return tenant.HasPermission(permission) ? await next(context) : AccessErrors.Forbidden.ToProblem();
    }
}

public static class PermissionEndpointExtensions
{
    /// <summary>Only callers whose roles at this gym include <paramref name="permission"/>; others get 403.</summary>
    public static RouteHandlerBuilder RequirePermission(this RouteHandlerBuilder builder, string permission)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (!RolePermissions.All.Contains(permission))
        {
            throw new ArgumentException($"Unknown permission '{permission}'.", nameof(permission));
        }

        return builder
            .AddEndpointFilter(new PermissionFilter(permission))
            .WithMetadata(new RequiredPermission(permission))
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }
}

/// <summary>Endpoint metadata: which permission an endpoint needs (lets tests list and check every endpoint).</summary>
public sealed record RequiredPermission(string Permission);
