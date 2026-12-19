using LiftArena.Identity.Domain;
using LiftArena.Identity.Tokens;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace LiftArena.Identity.Features;

/// <summary>
/// "Demo": the public demo (#207). Off unless Demo:Enabled. <see cref="Accounts"/> maps the roles a visitor can try to
/// the demo people made by --mode demo (#206); the emails must be demo accounts (<see cref="DemoAccounts"/>).
/// </summary>
internal sealed class DemoOptions
{
    public const string Section = "Demo";

    public bool Enabled { get; set; }

    public Dictionary<string, string> Accounts { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Owner"] = "owner@ironpeak.local",
        ["FrontDesk"] = "marija.ilievska@ironpeak.local",
        ["Trainer"] = "marko.trajkovski@ironpeak.local",
        ["Member"] = "elena.stojanovska@ironpeak.local",
    };
}

internal sealed record DemoLoginRequest(string Role, string? DeviceName);

/// <param name="Roles">The roles a visitor can sign in as, in this order on the page.</param>
internal sealed record DemoInfoResponse(bool Enabled, IReadOnlyList<string> Roles);

/// <summary>
/// "Log in as Owner / Front desk / Trainer / Member" without a password (#207). It is an ordinary session of the demo
/// person (same tokens, refresh and logout), so the whole app works as it does for real users; the demo accounts'
/// restrictions come from the access token's demo claim. Rate-limited per IP like login.
/// </summary>
internal static class DemoLoginEndpoints
{
    public static readonly Error Unavailable = Error.NotFound("identity.demo_unavailable", "The demo isn't available here.");

    public static void Map(RouteGroupBuilder auth)
    {
        auth.MapGet("/demo", Info).WithName("GetDemoInfo").WithSummary("Whether the public demo is on, and its roles");
        auth.MapPost("/demo", LogInAsync).WithName("DemoLogin").WithSummary("Sign in as a demo person by role (only when the demo is on)")
            .RequireRateLimiting(RateLimitPolicies.Demo).ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status429TooManyRequests);
    }

    private static Ok<DemoInfoResponse> Info(IOptions<DemoOptions> options) =>
        TypedResults.Ok(new DemoInfoResponse(options.Value.Enabled, options.Value.Enabled ? [.. options.Value.Accounts.Keys] : []));

    private static async Task<Results<Ok<TokenResponse>, ProblemHttpResult>> LogInAsync(
        DemoLoginRequest request, IOptions<DemoOptions> options, UserManager<User> users, RefreshTokens tokens, HttpContext http, CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled || !options.Value.Accounts.TryGetValue(request.Role ?? "", out var email) || !DemoAccounts.IsDemoEmail(email))
        {
            return Unavailable.ToProblem();
        }

        if (await users.FindByEmailAsync(email) is not { EmailConfirmed: true } user)
        {
            return Unavailable.ToProblem(); // the demo data hasn't been made yet (--mode demo)
        }

        var pair = await tokens.StartSessionAsync(user, LoginEndpoint.DeviceName(request.DeviceName, http), cancellationToken);
        return TypedResults.Ok(TokenResponse.From(pair));
    }
}
