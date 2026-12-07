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
        var name = mode == HostMode.Migrate ? "Migrations" : "Database";

        services.AddSingleton(sp =>
        {
            var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString(name)
                ?? throw new InvalidOperationException($"Missing setting ConnectionStrings:{name}.");

            return new NpgsqlDataSourceBuilder(connectionString)
                .UseLoggerFactory(sp.GetRequiredService<ILoggerFactory>())
                .Build();
        });

        services.AddSingleton<MigrationRunner>();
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
/// Development only: lets the app role log in with a local password (appsettings.Development.json). In Azure the role's
/// login and password are set by infrastructure (#12), never by the app.
/// </summary>
internal sealed class DevelopmentAppRoleLogin(NpgsqlDataSource dataSource) : IDevelopmentSeeder
{
    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"ALTER ROLE {DatabaseRoles.App} WITH LOGIN PASSWORD '{DatabaseRoles.App}'");
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
