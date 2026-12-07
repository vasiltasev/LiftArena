using LiftArena.SharedKernel.Persistence;

namespace LiftArena.Host.Persistence;

/// <summary>
/// "--mode migrate": applies each module's migrations in registration order (EF migration bundles cover one DbContext
/// each, so with a module per context this replaces a bundle per module), then seeds demo data in Development.
/// </summary>
public sealed partial class MigrationRunner(
    IEnumerable<IModuleDatabase> modules,
    IServiceProvider services,
    IHostEnvironment environment,
    ILogger<MigrationRunner> logger)
{
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        foreach (var module in modules)
        {
            LogMigrating(module.Schema);
            await module.MigrateAsync(services, cancellationToken);
        }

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

    [LoggerMessage(Level = LogLevel.Information, Message = "Applying migrations for schema {Schema}")]
    private partial void LogMigrating(string schema);

    [LoggerMessage(Level = LogLevel.Information, Message = "Development demo data seeded")]
    private partial void LogSeeded();

    [LoggerMessage(Level = LogLevel.Information, Message = "Migrations complete")]
    private partial void LogDone();
}
