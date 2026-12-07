using LiftArena.Host.Jobs;
using LiftArena.SharedKernel.Persistence;
using Npgsql;

namespace LiftArena.Host.Persistence;

/// <summary>
/// "--mode migrate": applies each module's migrations in registration order (EF migration bundles cover one DbContext
/// each, so with a module per context this replaces a bundle per module), then seeds demo data in Development.
/// </summary>
public sealed partial class MigrationRunner(
    IEnumerable<IModuleDatabase> modules,
    NpgsqlDataSource dataSource,
    IServiceProvider services,
    IHostEnvironment environment,
    ILogger<MigrationRunner> logger)
{
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        await EnsureAppRoleAsync(cancellationToken);

        foreach (var module in modules)
        {
            LogMigrating(module.Schema);
            await module.MigrateAsync(services, cancellationToken);
        }

        LogMigrating(BackgroundWork.HangfireSchema);
        await HangfireInstaller.InstallAsync(dataSource, cancellationToken);

        if (environment.IsDevelopment())
        {
            await using var scope = services.CreateAsyncScope();
            foreach (var seeder in scope.ServiceProvider.GetServices<IDevelopmentSeeder>())
            {
                await seeder.SeedAsync(cancellationToken);
            }

            LogSeeded();
        }

        LogDone();
        return 0;
    }

    /// <summary>
    /// The app role must exist before module migrations grant it access. Created without login; each environment gives
    /// it a login and password (Development: DevelopmentAppRoleLogin; Azure: infrastructure).
    /// </summary>
    private async Task EnsureAppRoleAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($$"""
            DO $$ BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{{DatabaseRoles.App}}') THEN
                    CREATE ROLE {{DatabaseRoles.App}} NOLOGIN;
                END IF;
            END $$;
            """);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Applying migrations for schema {Schema}")]
    private partial void LogMigrating(string schema);

    [LoggerMessage(Level = LogLevel.Information, Message = "Development demo data seeded")]
    private partial void LogSeeded();

    [LoggerMessage(Level = LogLevel.Information, Message = "Migrations complete")]
    private partial void LogDone();
}
