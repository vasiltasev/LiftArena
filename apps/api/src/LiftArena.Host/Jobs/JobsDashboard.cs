using System.Net;
using Hangfire;
using Microsoft.AspNetCore.Authorization;

namespace LiftArena.Host.Jobs;

/// <summary>
/// Hangfire's dashboard at /admin/jobs: queues, retries, failures, recurring jobs. Platform admins only; in Development
/// also anyone on this computer, so it can be used before login exists (#19).
/// </summary>
public static class JobsDashboard
{
    public const string Path = "/admin/jobs";
    public const string Policy = "JobsDashboard";

    /// <summary>
    /// The access rule as an authorization policy, so the dashboard is protected by the same ASP.NET authorization as
    /// every endpoint instead of Hangfire's own filter mechanism.
    /// </summary>
    public static IServiceCollection AddJobsDashboardPolicy(this IServiceCollection services)
    {
        services.AddSingleton<IAuthorizationHandler, JobsDashboardAccessHandler>();
        services.AddAuthorizationBuilder().AddPolicy(Policy, policy => policy.AddRequirements(new JobsDashboardAccess()));
        return services;
    }

    /// <summary>
    /// Mounted with endpoint routing like any endpoint, so <c>RequireAuthorization</c> applies the policy before Hangfire
    /// sees the request. Hangfire's own filter list is emptied: by default it allows only local requests, which would
    /// fight with the policy.
    /// </summary>
    public static IEndpointConventionBuilder MapJobsDashboard(this IEndpointRouteBuilder app) =>
        app.MapHangfireDashboard(Path, new DashboardOptions { Authorization = [], DashboardTitle = "LiftArena jobs" })
            .RequireAuthorization(Policy);
}

public sealed class JobsDashboardAccess : IAuthorizationRequirement;

public sealed class JobsDashboardAccessHandler(IHostEnvironment environment) : AuthorizationHandler<JobsDashboardAccess>
{
    /// <summary>Claim set by login (#19) for users with User.IsPlatformAdmin.</summary>
    public const string PlatformAdminClaim = LiftArena.SharedKernel.Authorization.AuthorizationPolicies.PlatformAdminClaim;

    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, JobsDashboardAccess requirement)
    {
        var isPlatformAdmin = context.User.HasClaim(PlatformAdminClaim, "true");
        var isLocalDevelopment = environment.IsDevelopment()
            && context.Resource is HttpContext http
            && http.Connection.RemoteIpAddress is { } ip
            && IPAddress.IsLoopback(ip);

        if (isPlatformAdmin || isLocalDevelopment)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
