namespace LiftArena.Host.Platform;

/// <summary>How the process runs (docs/architecture.md, "one image, several modes").</summary>
public enum HostMode
{
    /// <summary>REST API + SignalR; also runs background jobs while awake.</summary>
    Api,

    /// <summary>Runs due background work and exits; started every 5 minutes by a Container Apps Job.</summary>
    Worker,

    /// <summary>
    /// Applies every module's migrations and exits; runs once before a release with a database role that may change
    /// the schema (the API's own role can't). In Development it also seeds demo data.
    /// </summary>
    Migrate,
}

public static class HostModes
{
    /// <summary>
    /// True while the build generates the OpenAPI document. The generator starts the app (hosted services included)
    /// without any connection string, so background work must not start then. Microsoft's documented check.
    /// </summary>
    public static bool IsGeneratingOpenApiDocument =>
        System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";

    /// <summary>Reads <c>--mode api|worker|migrate</c> from the command line (or the <c>MODE</c> setting). Default: api.</summary>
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
            : throw new InvalidOperationException($"Unknown --mode '{value}'. Use 'api', 'worker' or 'migrate'.");
    }
}
