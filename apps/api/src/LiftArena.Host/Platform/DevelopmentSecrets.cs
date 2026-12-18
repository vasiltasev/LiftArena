namespace LiftArena.Host.Platform;

/// <summary>
/// The development keys in appsettings.Development.json are public (they're in the repository). Outside Development the
/// host refuses to start while any setting still holds one, so a missing Key Vault secret can never silently fall back to
/// a key anyone could read (#205). All development keys contain the marker <see cref="Marker"/>.
/// </summary>
public static class DevelopmentSecrets
{
    public const string Marker = "development-only";

    /// <summary>The settings (by name, never value) that hold a development key.</summary>
    public static IReadOnlyList<string> Find(IConfiguration configuration) =>
        [.. configuration.AsEnumerable()
            .Where(setting => setting.Value?.Contains(Marker, StringComparison.OrdinalIgnoreCase) == true)
            .Select(setting => setting.Key)
            .Order(StringComparer.Ordinal)];

    public static void EnsureNoneOutsideDevelopment(IConfiguration configuration, IHostEnvironment environment)
    {
        if (environment.IsDevelopment())
        {
            return;
        }

        var found = Find(configuration);
        if (found.Count > 0)
        {
            throw new InvalidOperationException(
                $"Development keys must not be used in {environment.EnvironmentName}; set real secrets for: {string.Join(", ", found)}.");
        }
    }
}
