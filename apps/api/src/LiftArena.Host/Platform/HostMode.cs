namespace LiftArena.Host.Platform;

/// <summary>How the process runs (docs/architecture.md, "one image, two modes").</summary>
public enum HostMode
{
    /// <summary>REST API + SignalR; also runs background jobs while awake.</summary>
    Api,

    /// <summary>Runs due background work and exits; started every 5 minutes by a Container Apps Job.</summary>
    Worker,
}

public static class HostModes
{
    /// <summary>Reads <c>--mode api|worker</c> from the command line (or the <c>MODE</c> setting). Default: api.</summary>
    public static HostMode Read(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var value = configuration["mode"];
        if (string.IsNullOrWhiteSpace(value))
        {
            return HostMode.Api;
        }

        return Enum.TryParse<HostMode>(value, ignoreCase: true, out var mode) && Enum.IsDefined(mode)
            ? mode
            : throw new InvalidOperationException($"Unknown --mode '{value}'. Use 'api' or 'worker'.");
    }
}
