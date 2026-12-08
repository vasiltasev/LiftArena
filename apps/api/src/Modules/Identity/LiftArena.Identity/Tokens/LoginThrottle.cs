using Microsoft.Extensions.Caching.Memory;

namespace LiftArena.Identity.Tokens;

/// <summary>
/// Slows password guessing without letting anyone lock someone else out (#76). Replaces ASP.NET Core Identity's hard
/// lockout (5 failures → account locked for everyone for 15 minutes), which anyone who knows an email address could use
/// to keep its owner out, and whose "locked out" answer revealed that the account exists.
/// <list type="bullet">
/// <item>Per email + client IP: 5 free attempts, then a wait of 30 s that doubles with every further failure (max 15 min).
/// The real owner on another network is not affected.</item>
/// <item>Per email across all IPs: 50 free attempts, then the same backoff. Stops slow guessing spread over many
/// addresses; reaching it takes a lot of effort, unlike the old lockout.</item>
/// </list>
/// Unknown emails are counted exactly like real ones, so the answers never reveal which accounts exist. Counters live in
/// memory and are forgotten an hour after the last failure. With several API instances each would count separately
/// (limits multiplied by the instance count); a shared store (Redis or a table) would be the next step then.
/// </summary>
internal sealed class LoginThrottle(IMemoryCache cache, TimeProvider clock)
{
    public const int FreeAttemptsPerClient = 5;
    public const int FreeAttemptsPerEmail = 50;
    private static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan Forget = TimeSpan.FromHours(1);

    /// <summary>How long this client must wait before trying this email again; null when it may try now.</summary>
    public TimeSpan? RetryAfter(string email, string? clientIp)
    {
        var now = clock.GetUtcNow();
        var waits = new[] { Wait(ClientKey(email, clientIp), now), Wait(EmailKey(email), now) };
        var longest = waits.Max();
        return longest > TimeSpan.Zero ? longest : null;
    }

    public void RecordFailure(string email, string? clientIp)
    {
        var now = clock.GetUtcNow();
        Fail(ClientKey(email, clientIp), FreeAttemptsPerClient, now);
        Fail(EmailKey(email), FreeAttemptsPerEmail, now);
    }

    /// <summary>The right password from this client: its counter starts over (the across-IPs counter just fades).</summary>
    public void RecordSuccess(string email, string? clientIp) => cache.Remove(ClientKey(email, clientIp));

    private TimeSpan Wait(string key, DateTimeOffset now) =>
        cache.TryGetValue(key, out Counter? counter) ? counter!.Remaining(now) : TimeSpan.Zero;

    private void Fail(string key, int freeAttempts, DateTimeOffset now)
    {
        var counter = cache.GetOrCreate(key, _ => new Counter())!;
        counter.Fail(freeAttempts, now);
        cache.Set(key, counter, Forget); // re-set to restart the hour after each failure
    }

    private static string Normalize(string email) => email.Trim().ToUpperInvariant();

    private static string ClientKey(string email, string? clientIp) => $"login:{Normalize(email)}:{clientIp ?? "unknown"}";

    private static string EmailKey(string email) => $"login:{Normalize(email)}";

    private sealed class Counter
    {
        private readonly Lock _lock = new();
        private int _failures;
        private DateTimeOffset _blockedUntil;

        public TimeSpan Remaining(DateTimeOffset now)
        {
            lock (_lock)
            {
                return _blockedUntil > now ? _blockedUntil - now : TimeSpan.Zero;
            }
        }

        public void Fail(int freeAttempts, DateTimeOffset now)
        {
            lock (_lock)
            {
                _failures++;
                var over = _failures - freeAttempts;
                if (over >= 0)
                {
                    var wait = FirstWait * Math.Pow(2, Math.Min(over, 10));
                    _blockedUntil = now + (wait < MaxWait ? wait : MaxWait);
                }
            }
        }
    }
}
