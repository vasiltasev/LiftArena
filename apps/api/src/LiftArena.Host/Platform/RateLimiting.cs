using System.Threading.RateLimiting;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.RateLimiting;

namespace LiftArena.Host.Platform;

/// <summary>
/// ASP.NET Core's built-in rate limiter (docs/api-design.md, "Rate limits"). Fixed windows per client IP; numbers can be
/// overridden with RateLimits:{policy}:PermitLimit / :Window. A rejected request gets 429 ProblemDetails with
/// code common.too_many_requests and a Retry-After header.
/// Behind Azure's proxy the client IP comes from X-Forwarded-For (ProxyHeaders, switched on by the deployment).
/// </summary>
public static class RateLimiting
{
    private static readonly (string Policy, int Permits, TimeSpan Window)[] Defaults =
    [
        (RateLimitPolicies.Login, 5, TimeSpan.FromMinutes(1)),
        (RateLimitPolicies.Demo, 20, TimeSpan.FromMinutes(1)),
        (RateLimitPolicies.Register, 3, TimeSpan.FromHours(1)),
        (RateLimitPolicies.AccountEmail, 5, TimeSpan.FromMinutes(1)),
        (RateLimitPolicies.Uploads, 10, TimeSpan.FromMinutes(1)),
        (RateLimitPolicies.CreateGym, 5, TimeSpan.FromHours(1)),
        (RateLimitPolicies.Invitations, 20, TimeSpan.FromMinutes(1)),
        (RateLimitPolicies.Scan, 60, TimeSpan.FromMinutes(1)),
        (RateLimitPolicies.KioskPair, 5, TimeSpan.FromMinutes(1)),
    ];

    public static IServiceCollection AddRateLimitingPlatform(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddRateLimiter(options =>
        {
            foreach (var (policy, permits, window) in Defaults)
            {
                var permitLimit = configuration.GetValue($"RateLimits:{policy}:PermitLimit", permits);
                var windowLength = configuration.GetValue($"RateLimits:{policy}:Window", window);

                // One counter per policy and client IP; per signed-in user for uploads and gym creation (several people
                // can share an IP, e.g. a gym's Wi-Fi, and these limits are about one account doing something endlessly).
                // Scans count per desk person or kiosk device (a busy reception shares one IP).
                var perUser = policy is RateLimitPolicies.Uploads or RateLimitPolicies.CreateGym or RateLimitPolicies.Scan;
                options.AddPolicy(policy, http => RateLimitPartition.GetFixedWindowLimiter(
                    perUser && (http.User.FindFirst("sub")?.Value ?? KioskDevice(http)) is { } who
                        ? $"user:{who}"
                        : http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = permitLimit, Window = windowLength, QueueLimit = 0 }));
            }

            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                // Same ProblemDetails shape as every other error; the code comes from the status (ApiPlatform).
                var problems = context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
                await problems.WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = context.HttpContext,
                    ProblemDetails = { Status = StatusCodes.Status429TooManyRequests, Title = "Too many requests" },
                });
            };
        });

        return services;
    }

    /// <summary>
    /// A kiosk's partition: the "gymId.deviceId" part of "Authorization: Kiosk gymId.deviceId.secret". The limiter runs
    /// before the token is checked, so a forged header only gets its own (equally limited) bucket.
    /// </summary>
    private static string? KioskDevice(HttpContext http)
    {
        var header = http.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Kiosk ", StringComparison.Ordinal))
        {
            return null;
        }

        var token = header["Kiosk ".Length..].Trim();
        var lastDot = token.LastIndexOf('.');
        return lastDot > 0 ? $"kiosk:{token[..lastDot]}" : null;
    }
}
