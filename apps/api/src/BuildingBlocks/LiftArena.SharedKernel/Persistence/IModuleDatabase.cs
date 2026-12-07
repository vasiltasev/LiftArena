using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.SharedKernel.Persistence;

/// <summary>One per module DbContext; lets "--mode migrate" apply every module's migrations in registration order.</summary>
public interface IModuleDatabase
{
    string Schema { get; }

    Type ContextType { get; }

    Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken);
}

internal sealed class ModuleDatabase<TContext>(string schema) : IModuleDatabase
    where TContext : DbContext
{
    public string Schema => schema;

    public Type ContextType => typeof(TContext);

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TContext>();
        await context.Database.MigrateAsync(cancellationToken);
    }
}

/// <summary>Demo data for local development, run by "--mode migrate" only in the Development environment.</summary>
public interface IDevelopmentSeeder
{
    Task SeedAsync(CancellationToken cancellationToken);
}
