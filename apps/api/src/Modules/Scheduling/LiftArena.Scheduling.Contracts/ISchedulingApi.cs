namespace LiftArena.Scheduling.Contracts;

/// <summary>What other modules may ask Scheduling. They never read Scheduling's tables directly.</summary>
public interface ISchedulingApi
{
    /// <summary>
    /// Whether an active class type or space uses this service (Billing asks before archiving it: a class type without
    /// its service couldn't say which allowance a booking spends). Inside the gym's request.
    /// </summary>
    Task<bool> IsServiceInUseAsync(Guid serviceId, CancellationToken cancellationToken);
}
