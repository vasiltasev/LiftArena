using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

public class MigrationTests(DatabaseFixture fixture)
{
    [Fact]
    public async Task Every_module_has_all_its_migrations_applied()
    {
        foreach (var context in ModuleContexts())
        {
            var pending = await context.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken);
            pending.ShouldBeEmpty($"{context.GetType().Name} has unapplied migrations.");
        }
    }

    [Fact]
    public void No_module_has_model_changes_without_a_migration()
    {
        // Catches "changed an entity, forgot dotnet ef migrations add".
        foreach (var context in ModuleContexts())
        {
            context.Database.HasPendingModelChanges().ShouldBeFalse(
                $"{context.GetType().Name}: the model changed but no migration was added.");
        }
    }

    private IEnumerable<DbContext> ModuleContexts()
    {
        var scope = fixture.Api.Services.CreateScope();
        return scope.ServiceProvider.GetServices<IModuleDatabase>()
            .Select(m => (DbContext)scope.ServiceProvider.GetRequiredService(m.ContextType));
    }
}
