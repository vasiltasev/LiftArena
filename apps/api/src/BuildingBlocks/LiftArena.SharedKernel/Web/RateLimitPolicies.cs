namespace LiftArena.SharedKernel.Web;

/// <summary>
/// Names of the rate limit policies the host defines (docs/api-design.md, "Rate limits"). Endpoints opt in with
/// <c>.RequireRateLimiting(RateLimitPolicies.Login)</c>.
/// </summary>
public static class RateLimitPolicies
{
    /// <summary>Login: 5 per minute per IP (slows password guessing; LoginThrottle adds a backoff per email on top).</summary>
    public const string Login = "auth-login";

    /// <summary>Register: 3 per hour per IP.</summary>
    public const string Register = "auth-register";

    /// <summary>Emails on request (forgot password, resend confirmation): 5 per minute per IP.</summary>
    public const string AccountEmail = "auth-email";

    /// <summary>Upload links (profile photo, later logos): 10 per minute per signed-in user.</summary>
    public const string Uploads = "uploads";
}
