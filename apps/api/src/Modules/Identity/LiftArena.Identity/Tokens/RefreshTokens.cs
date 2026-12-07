using System.Security.Cryptography;
using LiftArena.Identity.Domain;
using LiftArena.Identity.Persistence;
using LiftArena.SharedKernel.Domain;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace LiftArena.Identity.Tokens;

internal sealed record TokenPair(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt);

/// <summary>
/// Sessions and refresh token rotation (ADR 0007). Every refresh replaces the token; presenting a replaced token again
/// means two parties hold the same token (theft, or a replay), so the whole session is ended: the attacker and the
/// victim both have to log in again, and the attacker can't.
/// </summary>
internal sealed partial class RefreshTokens(
    IdentityModuleDbContext db,
    AccessTokens accessTokens,
    IOptions<AuthOptions> options,
    TimeProvider clock,
    ILogger<RefreshTokens> logger)
{
    /// <summary>Starts a new session (login) and issues its first tokens.</summary>
    public async Task<TokenPair> StartSessionAsync(User user, string deviceName, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var lifetime = options.Value.RefreshTokenLifetime;
        var session = UserSession.Start(user.Id, deviceName, now, lifetime);
        db.Sessions.Add(session);

        var (raw, token) = NewToken(session, user.Id, now + lifetime);
        db.RefreshTokens.Add(token);
        await db.SaveChangesAsync(cancellationToken);

        var (access, accessExpires) = accessTokens.Create(user, session.Id);
        return new TokenPair(access, accessExpires, raw, token.ExpiresAt);
    }

    /// <summary>Exchanges a refresh token for a new pair. The token's row is locked, so two refreshes can't both win.</summary>
    public async Task<Result<TokenPair>> RotateAsync(string rawToken, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var hash = Hash(rawToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // FOR UPDATE: a second refresh with the same token waits here, then sees it already replaced (reuse → ends the
        // session) instead of also getting new tokens.
        var token = await db.RefreshTokens
            .FromSql($"SELECT * FROM identity.refresh_tokens WHERE token_hash = {hash} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (token is null)
        {
            return IdentityErrors.RefreshTokenInvalid;
        }

        var session = await db.Sessions.SingleAsync(s => s.Id == token.SessionId, cancellationToken);
        if (!session.IsActive(now) || token.ExpiresAt <= now)
        {
            return IdentityErrors.RefreshTokenInvalid;
        }

        if (token.ReplacedByTokenId is not null)
        {
            session.End(SessionEndReason.TokenReuse, now);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            LogReuse(session.UserId, session.Id);
            return IdentityErrors.RefreshTokenInvalid;
        }

        var user = await db.Users.SingleAsync(u => u.Id == token.UserId, cancellationToken);
        var lifetime = options.Value.RefreshTokenLifetime;
        session.Touch(now, lifetime);
        var (raw, next) = NewToken(session, user.Id, now + lifetime);
        db.RefreshTokens.Add(next);
        token.ReplaceWith(next);

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var (access, accessExpires) = accessTokens.Create(user, session.Id);
        return new TokenPair(access, accessExpires, raw, next.ExpiresAt);
    }

    /// <summary>Logout: ends the session the token belongs to. Unknown tokens are ignored (logging out twice is fine).</summary>
    public async Task EndSessionByTokenAsync(string rawToken, CancellationToken cancellationToken)
    {
        var hash = Hash(rawToken);
        var token = await db.RefreshTokens.AsNoTracking().FirstOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
        if (token is not null)
        {
            await EndSessionsAsync(s => s.Id == token.SessionId, SessionEndReason.Logout, cancellationToken);
        }
    }

    public Task EndAllSessionsAsync(Guid userId, SessionEndReason reason, CancellationToken cancellationToken) =>
        EndSessionsAsync(s => s.UserId == userId, reason, cancellationToken);

    private async Task EndSessionsAsync(
        System.Linq.Expressions.Expression<Func<UserSession, bool>> which, SessionEndReason reason, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var sessions = await db.Sessions.Where(which).Where(s => s.EndedAt == null).ToListAsync(cancellationToken);
        foreach (var session in sessions)
        {
            session.End(reason, now);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static (string Raw, RefreshToken Token) NewToken(UserSession session, Guid userId, DateTimeOffset expiresAt)
    {
        var raw = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32)); // 256 bits from the OS's CSPRNG
        return (raw, RefreshToken.Issue(session.Id, userId, Hash(raw), expiresAt));
    }

    internal static string Hash(string rawToken) =>
        Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rawToken)));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refresh token reuse for user {UserId}: session {SessionId} ended")]
    private partial void LogReuse(Guid userId, Guid sessionId);
}
