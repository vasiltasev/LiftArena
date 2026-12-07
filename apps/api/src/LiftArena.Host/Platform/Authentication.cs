using System.Security.Claims;
using System.Text.Encodings.Web;
using LiftArena.SharedKernel.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace LiftArena.Host.Platform;

public static class Authentication
{
    /// <summary>
    /// Authentication + authorization services. Until JWT login exists (#19) the only scheme is a placeholder that never
    /// signs anyone in, so every endpoint that requires a user answers 401. Integration tests swap in a test scheme.
    /// </summary>
    public static IServiceCollection AddAuthenticationPlatform(this IServiceCollection services)
    {
        services
            .AddAuthentication(PendingLoginHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, PendingLoginHandler>(PendingLoginHandler.SchemeName, _ => { });
        services.AddAuthorization();

        // Who is calling, for audit columns and tenant resolution. Registered before modules, so it wins over their
        // "nobody" default.
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();
        return services;
    }
}

/// <summary>Placeholder until #19: authenticates nobody (requests stay anonymous; protected endpoints return 401).</summary>
internal sealed class PendingLoginHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "PendingLogin";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(AuthenticateResult.NoResult());
}

/// <summary>The user ID from the authenticated principal's "sub" claim (the JWT subject from #19).</summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid? UserId
    {
        get
        {
            var user = accessor.HttpContext?.User;
            var id = user?.FindFirstValue("sub") ?? user?.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(id, out var userId) ? userId : null;
        }
    }
}
