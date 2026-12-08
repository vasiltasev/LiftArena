using System.Security.Claims;
using LiftArena.Identity.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;

namespace LiftArena.Identity.Tokens;

/// <summary>
/// Runs after the JWT's signature and lifetime are checked (<see cref="JwtBearerEvents.OnTokenValidated"/>): the
/// token's session must still be active and its user not deleted. So logging out, revoking a device, changing or
/// resetting the password and deleting the account end access at once, not when the 15-minute token expires.
/// Platform admin is read from the database here too, so removing the flag takes effect on the next request.
/// Cost: one indexed lookup by primary key per authenticated request (a short cache could be added if it shows up in
/// traces; it would bring back a short delay before revocation).
/// </summary>
internal sealed class SessionCheck(IdentityModuleDbContext db, TimeProvider clock)
{
    public async Task ValidateAsync(TokenValidatedContext context)
    {
        var principal = context.Principal;
        if (!Guid.TryParse(principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var userId)
            || !Guid.TryParse(principal.FindFirst(AccessTokens.SessionClaim)?.Value, out var sessionId))
        {
            context.Fail("The token has no user or session.");
            return;
        }

        var now = clock.GetUtcNow();
        var access = await db.Sessions.AsNoTracking()
            .Where(s => s.Id == sessionId && s.UserId == userId && s.EndedAt == null && s.ExpiresAt > now)
            .Join(db.Users.Where(u => u.DeletedAt == null), s => s.UserId, u => u.Id, (s, u) => new { u.IsPlatformAdmin })
            .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

        if (access is null)
        {
            context.Fail("The session has ended.");
            return;
        }

        var identity = (ClaimsIdentity)principal.Identity!;
        foreach (var claim in identity.FindAll(AccessTokens.PlatformAdminClaim).ToList())
        {
            identity.RemoveClaim(claim);
        }

        if (access.IsPlatformAdmin)
        {
            identity.AddClaim(new Claim(AccessTokens.PlatformAdminClaim, "true"));
        }
    }
}
