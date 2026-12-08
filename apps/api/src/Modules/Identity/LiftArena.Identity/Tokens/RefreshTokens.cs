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
/// victim both have to log in again, and the attacker can't. One exception: within a short grace period after the
/// replacement, and only while the replacement itself is unused, the old token gets a new pair, because the likeliest
/// story is a response that never reached the phone (<see cref="AuthOptions.RefreshReuseGracePeriod"/>).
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

        // FOR UPDATE: a second refresh with the same token waits here, then sees it already replaced (grace period or
        // reuse) instead of both reading "not replaced yet" and both rotating.
        var token = await db.RefreshTokens
            .FromSql($"SELECT * FROM identity.refresh_tokens WHERE token_hash = {hash} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (token is null)
        {
            return IdentityErrors.RefreshTokenInvalid;
        }

        var session = await db.Sessions.SingleAsync(s => s.Id == token.SessionId, cancellationToken);
        var user = await db.Users.SingleAsync(u => u.Id == token.UserId, cancellationToken);
        if (!session.IsActive(now) || token.ExpiresAt <= now || user.DeletedAt is not null)
        {
            return IdentityErrors.RefreshTokenInvalid;
        }

        if (token.ReplacedByTokenId is { } replacementId)
        {
            if (!await WithinGracePeriodAsync(token, replacementId, now, cancellationToken))
            {
                session.End(SessionEndReason.TokenReuse, now);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                LogReuse(session.UserId, session.Id);
                return IdentityErrors.RefreshTokenInvalid;
            }

            LogGraceReuse(session.UserId, session.Id);
        }

        var lifetime = options.Value.RefreshTokenLifetime;
        session.Touch(now, lifetime);
        var (raw, next) = NewToken(session, user.Id, now + lifetime);
        db.RefreshTokens.Add(next);
        if (token.ReplacedByTokenId is null)
        {
            token.ReplaceWith(next, now);
        }

        // In the grace period the old token keeps pointing at its first replacement and the clock isn't restarted, so
        // it can't be replayed for longer than the grace period. The unused first replacement simply expires.

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var (access, accessExpires) = accessTokens.Create(user, session.Id);
        return new TokenPair(access, accessExpires, raw, next.ExpiresAt);
    }

    /// <summary>
    /// Lost-response grace: the token was replaced only moments ago and its replacement hasn't been used yet. If the
    /// replacement has been used, the client clearly did receive it, so this is a second copy of the token: theft.
    /// </summary>
    private async Task<bool> WithinGracePeriodAsync(RefreshToken token, Guid replacementId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // A zero period switches the grace off. (Not just "elapsed > period": `now` is read before waiting for the row
        // lock, so a refresh that waited behind the one that rotated can see the replacement as slightly in the future.)
        var grace = options.Value.RefreshReuseGracePeriod;
        if (grace <= TimeSpan.Zero || token.ReplacedAt is not { } replacedAt || now - replacedAt > grace)
        {
            return false;
        }

        var replacementUsed = await db.RefreshTokens.AnyAsync(t => t.Id == replacementId && t.ReplacedByTokenId != null, cancellationToken);
        return !replacementUsed;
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Refresh token of user {UserId} reused within the grace period (session {SessionId}); new tokens issued")]
    private partial void LogGraceReuse(Guid userId, Guid sessionId);
}
