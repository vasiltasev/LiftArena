using System.Net;
using System.Security.Claims;
using Hangfire;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.HttpResults;

namespace LiftArena.Host.Jobs;

/// <summary>
/// Hangfire's dashboard at /admin/jobs: queues, retries, failures, recurring jobs. Platform admins only; in Development
/// also anyone on this computer, so it can be used before login exists (#19).
/// <para>
/// A browser opening the page sends no access token (it lives in the web app's memory), so a platform admin first asks
/// for a link (review item 14): <c>POST /api/v1/admin/jobs-link</c> returns a signed URL valid for 2 minutes; opening it
/// sets a cookie valid for one hour, readable only by the server, sent only to /admin/jobs.
/// </para>
/// </summary>
public static class JobsDashboard
{
    public const string Path = "/admin/jobs";
    public const string Policy = "JobsDashboard";
    public const string Cookie = "liftarena_jobs";
    public const string LoginPath = "/admin/jobs-login";
    private const string LinkPurpose = "LiftArena.JobsDashboard.Link";
    private const string CookiePurpose = "LiftArena.JobsDashboard.Cookie";

    internal sealed record JobsLink(Uri Url, DateTimeOffset ExpiresAt);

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
    public static IEndpointConventionBuilder MapJobsDashboard(this IEndpointRouteBuilder app)
    {
        app.MapGet(LoginPath, LogIn).ExcludeFromDescription();
        return app.MapHangfireDashboard(Path, new DashboardOptions { Authorization = [], DashboardTitle = "LiftArena jobs" })
            .RequireAuthorization(Policy);
    }

    /// <summary>The link for the admin page's "Open the jobs dashboard" button.</summary>
    public static ApiGroups MapJobsDashboardLink(this ApiGroups groups)
    {
        groups.Admin.MapPost("/jobs-link", CreateLink).WithName("CreateJobsDashboardLink").WithTags("Admin")
            .WithSummary("A 2-minute link that opens the background jobs dashboard in a browser (platform admin)");
        return groups;
    }

    private static Ok<JobsLink> CreateLink(HttpContext http, IDataProtectionProvider protection, TimeProvider clock)
    {
        var userId = http.User.FindFirstValue("sub") ?? "";
        var expires = clock.GetUtcNow().AddMinutes(2);
        var token = protection.CreateProtector(LinkPurpose).ToTimeLimitedDataProtector().Protect(userId, expires);
        var url = new Uri($"{http.Request.Scheme}://{http.Request.Host}{LoginPath}?token={Uri.EscapeDataString(token)}");
        return TypedResults.Ok(new JobsLink(url, expires));
    }

    private static IResult LogIn(string? token, HttpContext http, IDataProtectionProvider protection, TimeProvider clock)
    {
        string userId;
        try
        {
            userId = protection.CreateProtector(LinkPurpose).ToTimeLimitedDataProtector().Unprotect(token ?? "");
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return Results.Unauthorized(); // expired, changed or made up
        }

        var expires = clock.GetUtcNow().AddHours(1);
        http.Response.Cookies.Append(Cookie, protection.CreateProtector(CookiePurpose).ToTimeLimitedDataProtector().Protect(userId, expires), new CookieOptions
        {
            HttpOnly = true,
            Secure = http.Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            Path = Path,
            Expires = expires,
        });
        return Results.Redirect(Path);
    }

    /// <summary>Whether the request carries a valid dashboard cookie.</summary>
    internal static bool HasValidCookie(HttpContext http, IDataProtectionProvider protection)
    {
        if (!http.Request.Cookies.TryGetValue(Cookie, out var value))
        {
            return false;
        }

        try
        {
            return protection.CreateProtector(CookiePurpose).ToTimeLimitedDataProtector().Unprotect(value).Length > 0;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return false;
        }
    }
}

public sealed class JobsDashboardAccess : IAuthorizationRequirement;

public sealed class JobsDashboardAccessHandler(IHostEnvironment environment, IDataProtectionProvider protection) : AuthorizationHandler<JobsDashboardAccess>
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

        var hasCookie = context.Resource is HttpContext request && JobsDashboard.HasValidCookie(request, protection);

        if (isPlatformAdmin || isLocalDevelopment || hasCookie)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
