namespace LiftArena.Notifications.Contracts;

/// <summary>What the host's jobs ask the Notifications module (#164).</summary>
public interface INotificationsApi
{
    /// <summary>Deletes notifications (and their deliveries) older than <paramref name="olderThan"/>. Daily.</summary>
    Task<int> CleanupAsync(TimeSpan olderThan, CancellationToken cancellationToken);

    /// <summary>Sends the deliveries that are due (email now; push with #168). Every minute; safe to run repeatedly.</summary>
    Task<int> SendDueAsync(CancellationToken cancellationToken);
}
