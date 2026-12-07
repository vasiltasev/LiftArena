using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LiftArena.IntegrationTests;

/// <summary>
/// Test-only authentication: the user ID comes from a header (without it, the real JWT bearer scheme decides). Lives only in the test project, so it can never be
/// enabled in a deployed app. Real JWT login replaces the placeholder in #19; these tests keep working unchanged.
/// </summary>
internal sealed class TestLogin(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string Header = "X-Test-User";
    public const string PlatformAdminHeader = "X-Test-Platform-Admin";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(Header, out var userId))
        {
            // No test header: a real request with a real JWT (the auth tests use this path).
            return Context.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme);
        }

        var identity = new ClaimsIdentity([new Claim("sub", userId.ToString())], SchemeName);
        if (Request.Headers.ContainsKey(PlatformAdminHeader))
        {
            identity.AddClaim(new Claim("platform_admin", "true"));
        }

        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
