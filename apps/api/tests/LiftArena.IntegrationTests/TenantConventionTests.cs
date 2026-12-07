using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LiftArena.IntegrationTests;

/// <summary>
/// Makes "every tenant table has a GymId, a query filter and an RLS policy" a rule the build enforces for every module,
/// current and future, instead of something to remember.
/// </summary>
public class TenantConventionTests(DatabaseFixture fixture)
{
    [Fact]
    public void Every_entity_declares_whether_it_is_tenant_scoped()
    {
        var undecided = EntityTypes()
            .Where(t => typeof(ITenantScoped).IsAssignableFrom(t.ClrType) == typeof(INotTenantScoped).IsAssignableFrom(t.ClrType))
            .Select(t => t.ClrType.FullName)
            .ToList();

        undecided.ShouldBeEmpty("Implement exactly one of ITenantScoped (has GymId) or INotTenantScoped.");
    }

    [Fact]
    public void Every_tenant_scoped_entity_has_a_query_filter()
    {
        var unfiltered = TenantEntityTypes()
            .Where(t => t.GetDeclaredQueryFilters().Count == 0)
            .Select(t => t.ClrType.FullName)
            .ToList();

        unfiltered.ShouldBeEmpty();
    }

    [Fact]
    public async Task Every_tenant_scoped_table_has_row_level_security_and_a_policy()
    {
        await using var dataSource = NpgsqlDataSource.Create(fixture.AdminConnectionString);
        var missing = new List<string>();

        foreach (var table in TenantEntityTypes().Select(t => (Schema: t.GetSchema()!, Table: t.GetTableName()!)).Distinct())
        {
            await using var command = dataSource.CreateCommand(
                """
                SELECT c.relrowsecurity AND EXISTS (SELECT 1 FROM pg_policies p WHERE p.schemaname = $1 AND p.tablename = $2)
                FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = $1 AND c.relname = $2
                """);
            command.Parameters.Add(new NpgsqlParameter { Value = table.Schema });
            command.Parameters.Add(new NpgsqlParameter { Value = table.Table });

            if (await command.ExecuteScalarAsync(TestContext.Current.CancellationToken) is not true)
            {
                missing.Add($"{table.Schema}.{table.Table}");
            }
        }

        missing.ShouldBeEmpty("Add migrationBuilder.EnableTenantIsolation(schema, table) to the migration.");
    }

    [Fact]
    public async Task Every_table_with_a_gym_id_belongs_to_a_tenant_scoped_entity()
    {
        var tenantTables = TenantEntityTypes().Select(t => $"{t.GetSchema()}.{t.GetTableName()}").ToHashSet();
        var schemas = fixture.Api.Services.GetServices<IModuleDatabase>().Select(m => m.Schema).ToArray();

        await using var dataSource = NpgsqlDataSource.Create(fixture.AdminConnectionString);
        await using var command = dataSource.CreateCommand(
            "SELECT table_schema || '.' || table_name FROM information_schema.columns WHERE column_name = 'gym_id' AND table_schema = ANY($1)");
        command.Parameters.Add(new NpgsqlParameter { Value = schemas });

        var tablesWithGymId = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken))
        {
            while (await reader.ReadAsync(TestContext.Current.CancellationToken))
            {
                tablesWithGymId.Add(reader.GetString(0));
            }
        }

        tablesWithGymId.ShouldNotBeEmpty();
        tablesWithGymId.Where(t => !tenantTables.Contains(t)).ShouldBeEmpty(
            "A table has gym_id but its entity isn't ITenantScoped (so it has no filter or policy).");
    }

    private IEnumerable<IEntityType> TenantEntityTypes() =>
        EntityTypes().Where(t => typeof(ITenantScoped).IsAssignableFrom(t.ClrType));

    private List<IEntityType> EntityTypes()
    {
        using var scope = fixture.Api.Services.CreateScope();
        return scope.ServiceProvider.GetServices<IModuleDatabase>()
            .Select(m => (DbContext)scope.ServiceProvider.GetRequiredService(m.ContextType))
            .SelectMany(context => context.Model.GetEntityTypes())
            .ToList();
    }
}
