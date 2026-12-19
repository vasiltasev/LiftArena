namespace LiftArena.SharedKernel.Web;

/// <summary>
/// Names of the rate limit policies the host defines (docs/api-design.md, "Rate limits"). Endpoints opt in with
/// <c>.RequireRateLimiting(RateLimitPolicies.Login)</c>.
/// </summary>
public static class RateLimitPolicies
{
    /// <summary>Login: 5 per minute per IP (slows password guessing; LoginThrottle adds a backoff per email on top).</summary>
    public const string Login = "auth-login";

    /// <summary>Demo login (#207): 20 per minute per IP, room for switching roles, not for scripting sessions.</summary>
    public const string Demo = "auth-demo";

    /// <summary>Register: 3 per hour per IP.</summary>
    public const string Register = "auth-register";

    /// <summary>Emails on request (forgot password, resend confirmation): 5 per minute per IP.</summary>
    public const string AccountEmail = "auth-email";

    /// <summary>Upload links (profile photo, later logos): 10 per minute per signed-in user.</summary>
    public const string Uploads = "uploads";

    /// <summary>Creating gyms: 5 per hour per signed-in user (with the 2-trial-gyms rule, against throwaway gyms).</summary>
    public const string CreateGym = "gym-create";

    /// <summary>Invitation links (preview, accept): 20 per minute per IP, against guessing at tokens.</summary>
    public const string Invitations = "invitations";

    /// <summary>QR scans: per signed-in user or kiosk device (api-design: 60/min/device).</summary>
    public const string Scan = "scan";

    /// <summary>Kiosk pairing codes are short (6 digits): few guesses per IP.</summary>
    public const string KioskPair = "kiosk-pair";
}
