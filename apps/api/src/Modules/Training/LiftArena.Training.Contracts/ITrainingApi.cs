namespace LiftArena.Training.Contracts;

/// <summary>What other parts of the app may ask the Training module (#183).</summary>
public interface ITrainingApi
{
    /// <summary>
    /// Finishes workouts still open after their day ended in the gym's time zone (people forget to tap "Finish").
    /// Returns how many were finished. Safe to run any time.
    /// </summary>
    Task<int> FinishWorkoutsOfPastDaysAsync(CancellationToken cancellationToken);
}
