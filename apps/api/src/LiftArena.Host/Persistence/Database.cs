using LiftArena.Host.Platform;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using LiftArena.SharedKernel.Persistence;
using Npgsql;

namespace LiftArena.Host.Persistence;

public static class Database
{
    /// <summary>
    /// One <see cref="NpgsqlDataSource"/> (connection pool) shared by every module's DbContext. API and worker connect
    /// with "ConnectionStrings:Database"; migrate mode with "ConnectionStrings:Migrations", a role allowed to change
    /// the schema. Read when first used, so tests can supply the connection string late.
    /// </summary>
    public static IServiceCollection AddDatabase(this IServiceCollection services, HostMode mode)
    {
        var name = mode is HostMode.Migrate or HostMode.Demo ? "Migrations" : "Database";

        services.AddSingleton(sp =>
        {
            var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString(name)
                ?? throw new InvalidOperationException($"Missing setting ConnectionStrings:{name}.");

            return new NpgsqlDataSourceBuilder(connectionString)
                .UseLoggerFactory(sp.GetRequiredService<ILoggerFactory>())
                .Build();
        });

        services.AddSingleton<MigrationRunner>();
        services.AddSingleton<Demo.DemoSeeder>();
        services.AddScoped<IDevelopmentSeeder, DevelopmentAppRoleLogin>();
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);
        return services;
    }
}

/// <summary>Readiness: the database answers a trivial query. One check for the shared database, not one per module.</summary>
internal sealed class DatabaseHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var command = dataSource.CreateCommand("SELECT 1");
            await command.ExecuteScalarAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (NpgsqlException ex)
        {
            return HealthCheckResult.Unhealthy("Database unreachable", ex);
        }
    }
}

/// <summary>
/// Development only: lets the app role log in with the password from the API's own connection string
/// (ConnectionStrings:Database, e.g. from .env in Docker Compose), so the two can never disagree. Does nothing when that
/// connection string uses another user. In Azure the role's login is set by infrastructure (#12), never by the app.
/// </summary>
internal sealed class DevelopmentAppRoleLogin(NpgsqlDataSource dataSource, IConfiguration configuration) : IDevelopmentSeeder
{
    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        var appConnection = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("Database"));
        if (appConnection.Username != DatabaseRoles.App || string.IsNullOrEmpty(appConnection.Password))
        {
            return;
        }

        // ALTER ROLE can't take a parameter for the password, so quotes are escaped as SQL requires.
        var password = appConnection.Password.Replace("'", "''", StringComparison.Ordinal);
        await using var command = dataSource.CreateCommand($"ALTER ROLE {DatabaseRoles.App} WITH LOGIN PASSWORD '{password}'");
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
