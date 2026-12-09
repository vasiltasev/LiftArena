using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace LiftArena.SharedKernel.Web;

/// <summary>
/// One Idempotency-Key the API has seen (docs/api-design.md, "Reliability"). Every module gets an idempotency_keys
/// table from ModuleDbContext, like the outbox. Belongs to a person, not a gym (the gym is part of the endpoint path),
/// so it isn't tenant-isolated; rows are kept 24 hours.
/// </summary>
public sealed class IdempotencyRecord : INotTenantScoped
{
    public Guid UserId { get; init; }

    /// <summary>Method and path, e.g. "POST /api/v1/gyms/{id}/members/{id}/plans": one key can't be reused elsewhere.</summary>
    public required string Endpoint { get; init; }

    public required string Key { get; init; }

    /// <summary>SHA-256 of the request, so the same key with a different body is refused instead of replayed.</summary>
    public required string RequestHash { get; init; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public int? StatusCode { get; set; }

    public string? ResponseBody { get; set; }

    public string? Location { get; set; }
}

/// <summary>
/// Endpoint filter: a request repeated with the same Idempotency-Key (a phone retrying on a bad connection, a double
/// click) gets the first answer again instead of acting twice. Flow: claim the key with an insert (unique per person +
/// endpoint + key) → run the handler → store a 2xx answer, or release the key on errors so the client can fix and
/// retry. A second request while the first is still running gets 409; the same key with a different body gets 422.
/// </summary>
/// <remarks>
/// The handler's own changes and storing the answer are two transactions. If the process died between them, the key
/// would stay "in progress"; after <see cref="AbandonedAfter"/> it can be claimed again, which in that rare case
/// repeats the action. Making them one transaction would need every handler to share the filter's DbContext.
/// </remarks>
public sealed class IdempotencyFilter<TContext>(TimeProvider clock) : IEndpointFilter
    where TContext : ModuleDbContext
{
    private static TimeSpan KeptFor => Idempotency.KeptFor;
    private static TimeSpan AbandonedAfter => Idempotency.AbandonedAfter;
    private const string Header = Idempotency.Header;

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var http = context.HttpContext;
        var key = http.Request.Headers[Header].ToString();
        if (key.Length is 0 or > 100)
        {
            return Error.Validation("common.idempotency_key_required", $"Send an {Header} header (1–100 characters).").ToProblem();
        }

        var userId = http.RequestServices.GetRequiredService<ICurrentUser>().UserId
            ?? throw new InvalidOperationException("Idempotent endpoints need a signed-in user.");
        var endpoint = $"{http.Request.Method} {http.Request.Path}";
        var hash = Hash(endpoint, context.Arguments, http);
        var now = clock.GetUtcNow();

        await using var scope = http.RequestServices.CreateAsyncScope(); // its own DbContext: the handler's stays untouched
        var db = scope.ServiceProvider.GetRequiredService<TContext>();
        var records = db.Set<IdempotencyRecord>();

        var existing = await records.FirstOrDefaultAsync(r => r.UserId == userId && r.Endpoint == endpoint && r.Key == key, http.RequestAborted);
        if (existing is not null && existing.StartedAt < now - KeptFor)
        {
            records.Remove(existing); // expired: a new request with an old key
            await db.SaveChangesAsync(http.RequestAborted);
            existing = null;
        }

        if (existing is not null)
        {
            if (existing.RequestHash != hash)
            {
                return Error.Validation("common.idempotency_key_reused", "This key was used for a different request.").ToProblem(StatusCodes.Status422UnprocessableEntity);
            }

            if (existing.CompletedAt is not null)
            {
                return Replay(http, existing);
            }

            if (existing.StartedAt > now - AbandonedAfter)
            {
                return Error.Conflict("common.idempotency_in_progress", "The same request is still being processed.").ToProblem();
            }

            existing.StartedAt = now; // abandoned (see remarks): take it over
            await db.SaveChangesAsync(http.RequestAborted);
        }
        else
        {
            existing = new IdempotencyRecord { UserId = userId, Endpoint = endpoint, Key = key, RequestHash = hash, StartedAt = now };
            records.Add(existing);
            try
            {
                await db.SaveChangesAsync(http.RequestAborted);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return Error.Conflict("common.idempotency_in_progress", "The same request is still being processed.").ToProblem();
            }
        }

        object? result;
        try
        {
            result = await next(context);
        }
        catch
        {
            await ReleaseAsync(db, existing);
            throw;
        }

        if (Unwrap(result) is { } success && success.StatusCode is >= 200 and < 300)
        {
            var json = http.RequestServices.GetRequiredService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;
            existing.StatusCode = success.StatusCode;
            existing.ResponseBody = success.Value is null ? null : JsonSerializer.Serialize(success.Value, success.Value.GetType(), json);
            existing.Location = success.Location;
            existing.CompletedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(CancellationToken.None); // the action happened: record it even if the client left
        }
        else
        {
            await ReleaseAsync(db, existing); // a refusal (400, 409, ...) isn't remembered: fix the request and retry
        }

        return result;
    }

    private static async Task ReleaseAsync(TContext db, IdempotencyRecord record)
    {
        db.Set<IdempotencyRecord>().Remove(record);
        await db.SaveChangesAsync(CancellationToken.None);
    }

    private static IResult Replay(HttpContext http, IdempotencyRecord record)
    {
        if (record.Location is not null)
        {
            http.Response.Headers.Location = record.Location;
        }

        http.Response.Headers["Idempotent-Replayed"] = "true";
        return record.ResponseBody is null
            ? TypedResults.StatusCode(record.StatusCode ?? StatusCodes.Status200OK)
            : TypedResults.Text(record.ResponseBody, "application/json", Encoding.UTF8, record.StatusCode);
    }

    private sealed record Success(int? StatusCode, object? Value, string? Location);

    /// <summary>The concrete result inside a Results&lt;A, B&gt; union, as status + value + Location.</summary>
    private static Success? Unwrap(object? result)
    {
        while (result is INestedHttpResult nested)
        {
            result = nested.Result;
        }

        return result is IStatusCodeHttpResult status
            ? new Success(status.StatusCode, (result as IValueHttpResult)?.Value, result.GetType().GetProperty("Location")?.GetValue(result) as string)
            : null;
    }

    /// <summary>The path plus the request body objects (records); services and cancellation tokens are left out.</summary>
    private static string Hash(string endpoint, IList<object?> arguments, HttpContext http)
    {
        var json = http.RequestServices.GetRequiredService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;
        var bodies = arguments.Where(a => a is not null && a.GetType().GetProperty("EqualityContract", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance) is not null)
            .Select(a => JsonSerializer.Serialize(a, a!.GetType(), json));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint + "\n" + string.Join("\n", bodies))));
    }
}

public static class Idempotency
{
    public const string Header = "Idempotency-Key";

    /// <summary>How long a key is remembered (docs/api-design.md: 24 hours).</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromHours(24);

    /// <summary>A key "in progress" longer than this is treated as abandoned (see IdempotencyFilter remarks).</summary>
    public static readonly TimeSpan AbandonedAfter = TimeSpan.FromMinutes(2);
}

public static class IdempotencyExtensions
{
    /// <summary>
    /// Requires an Idempotency-Key header and replays the first answer for repeats (24 h). <typeparamref name="TContext"/>
    /// is the module's DbContext, whose schema holds the keys.
    /// </summary>
    public static RouteHandlerBuilder WithIdempotency<TContext>(this RouteHandlerBuilder builder)
        where TContext : ModuleDbContext =>
        builder.AddEndpointFilter<IdempotencyFilter<TContext>>()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
}
