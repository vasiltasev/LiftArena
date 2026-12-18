using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Http.HttpResults;

namespace LiftArena.Host.Jobs;

/// <summary>
/// Failed (parked) outbox and inbox messages for the platform admin (review item 10): how many per module, and "retry
/// them all" once the cause is fixed. They are deleted after <see cref="MessagingCleanup.KeepFailed"/>.
/// </summary>
public static class MessagingAdmin
{
    internal sealed record FailedMessages(IReadOnlyDictionary<string, int> PerModule, int Total);

    internal sealed record RetriedMessages(int Retried);

    public static ApiGroups MapMessagingAdmin(this ApiGroups groups)
    {
        groups.Admin.MapGet("/messaging/failed", CountAsync).WithName("AdminGetFailedMessages").WithTags("Admin")
            .WithSummary("Outbox and inbox messages that gave up, per module");
        groups.Admin.MapPost("/messaging/retry-failed", RetryAsync).WithName("AdminRetryFailedMessages").WithTags("Admin")
            .WithSummary("Give every failed outbox and inbox message a new set of attempts");
        return groups;
    }

    private static async Task<Ok<FailedMessages>> CountAsync(MessagingCleanup messaging, CancellationToken cancellationToken)
    {
        var counts = await messaging.CountFailedAsync(cancellationToken);
        return TypedResults.Ok(new FailedMessages(counts, counts.Values.Sum()));
    }

    private static async Task<Ok<RetriedMessages>> RetryAsync(MessagingCleanup messaging, CancellationToken cancellationToken) =>
        TypedResults.Ok(new RetriedMessages(await messaging.RetryFailedAsync(cancellationToken)));
}
