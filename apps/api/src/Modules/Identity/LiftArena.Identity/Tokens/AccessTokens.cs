using System.Security.Claims;
using LiftArena.Identity.Domain;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace LiftArena.Identity.Tokens;

/// <summary>
/// Short-lived JWT access tokens. They carry only who the user is (sub), which session (sid) and whether they are a
/// platform admin; never gym roles, which are looked up per request so a revoked role takes effect at once (CLAUDE.md).
/// Every request also checks that the session is still active and re-reads platform admin (<see cref="SessionCheck"/>).
/// HMAC-SHA256: one API both signs and checks, so a shared secret is enough (asymmetric keys would matter if other
/// services had to verify tokens without being able to create them).
/// </summary>
internal sealed class AccessTokens(IOptions<AuthOptions> options, TimeProvider clock)
{
    public const string SessionClaim = "sid";
    public const string PlatformAdminClaim = LiftArena.SharedKernel.Authorization.AuthorizationPolicies.PlatformAdminClaim;

    public (string Token, DateTimeOffset ExpiresAt) Create(User user, Guid sessionId)
    {
        var settings = options.Value;
        var now = clock.GetUtcNow();
        var expires = now + settings.AccessTokenLifetime;

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(SessionClaim, sessionId.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.CreateVersion7().ToString()),
        };
        if (user.IsPlatformAdmin)
        {
            claims.Add(new Claim(PlatformAdminClaim, "true"));
        }

        if (LiftArena.SharedKernel.Authorization.DemoAccounts.IsDemoEmail(user.Email))
        {
            claims.Add(new Claim(LiftArena.SharedKernel.Authorization.DemoAccounts.Claim, "true")); // a shared demo account (#207)
        }

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = settings.Issuer,
            Audience = settings.Audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(settings.SigningKeyBytes), SecurityAlgorithms.HmacSha256),
        });

        return (token, expires);
    }

    /// <summary>How the JwtBearer handler checks incoming tokens; the same settings that sign them.</summary>
    public static TokenValidationParameters ValidationParameters(AuthOptions settings) => new()
    {
        ValidIssuer = settings.Issuer,
        ValidAudience = settings.Audience,
        IssuerSigningKey = new SymmetricSecurityKey(settings.SigningKeyBytes),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = JwtRegisteredClaimNames.Sub,
    };
}
