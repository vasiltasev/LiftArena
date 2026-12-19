using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace LiftArena.SharedKernel.Authorization;

/// <summary>
/// The public demo's accounts (#206, #207): the people of the demo gyms, recognised by their email domain. Anyone can
/// sign in as them, so a few things are refused for them: anything that lasts past the nightly reset outside the demo
/// gyms (new gyms, Stripe accounts), reaches real people (staff invitations), shows uploaded pictures publicly, or would
/// lock the next visitor out (password, profile, deleting the account).
/// </summary>
public static class DemoAccounts
{
    /// <summary>Access token claim for demo accounts, so endpoints can refuse without a database lookup.</summary>
    public const string Claim = "demo";

    public static readonly IReadOnlyList<string> Domains = ["ironpeak.local", "zenflow.local"];

    public static readonly Error NotInDemo =
        Error.Forbidden("common.demo_not_allowed", "The demo doesn't allow this. Create your own account to try it.");

    public static bool IsDemoEmail(string? email) =>
        email is not null && Domains.Any(d => email.EndsWith("@" + d, StringComparison.OrdinalIgnoreCase));

    /// <summary>403 common.demo_not_allowed for demo accounts; everyone else goes through.</summary>
    public static TBuilder RefuseInDemo<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.AddEndpointFilter(async (context, next) =>
            context.HttpContext.User.HasClaim(Claim, "true") ? NotInDemo.ToProblem() : await next(context));
        return builder;
    }
}
