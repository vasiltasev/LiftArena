namespace LiftArena.Notifications.InApp;

/// <summary>
/// Quiet hours 22:00–08:00 in the gym's local time (#165, CLAUDE.md Module 5): push messages wait until 08:00, except
/// urgent ones. Pure, so it's unit-tested (including the nights the clocks change).
/// </summary>
internal static class QuietHours
{
    public static readonly TimeOnly Starts = new(22, 0);
    public static readonly TimeOnly Ends = new(8, 0);

    /// <returns><paramref name="now"/> outside quiet hours, else the next local 08:00 (as an instant).</returns>
    public static DateTimeOffset NotBefore(DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var time = TimeOnly.FromDateTime(local.DateTime);
        if (time >= Ends && time < Starts)
        {
            return now;
        }

        var day = DateOnly.FromDateTime(local.DateTime);
        var morning = (time >= Starts ? day.AddDays(1) : day).ToDateTime(Ends);
        return new DateTimeOffset(morning, zone.GetUtcOffset(morning)).ToUniversalTime();
    }
}
