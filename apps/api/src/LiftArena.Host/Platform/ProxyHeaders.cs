using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace LiftArena.Host.Platform;

/// <summary>
/// The real client IP and scheme behind Azure Container Apps' ingress (review item 5). Without this every request
/// seems to come from the proxy, so the per-IP rate limits (login, register, account emails) would count all users
/// together. Switched on only where a proxy is in front (ProxyHeaders:Enabled, set by the deployment): without a proxy a
/// client could send its own X-Forwarded-For and pick any IP.
/// </summary>
public static class ProxyHeaders
{
    public const string Section = "ProxyHeaders";

    public static IServiceCollection AddProxyHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

            // One proxy hop: only the right-most X-Forwarded-For entry is used, the one the ingress itself appended. An
            // entry a client sent is further left and ignored, so a client can't choose its IP.
            options.ForwardLimit = 1;

            // The ingress has no fixed address, and the app is reachable only through it: trust the hop in front of
            // us, unless specific networks are configured (ProxyHeaders:KnownNetworks, e.g. "10.0.0.0/16").
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            foreach (var network in configuration.GetSection($"{Section}:KnownNetworks").Get<string[]>() ?? [])
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }
        });
        return services;
    }

    public static WebApplication UseProxyHeaders(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Configuration.GetValue($"{Section}:Enabled", false))
        {
            app.UseForwardedHeaders(); // first: everything after it (logs, rate limits, login throttle) sees the client
        }

        return app;
    }
}
