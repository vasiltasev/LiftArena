using LiftArena.Host.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(LiftArena.IntegrationTests.DatabaseFixture))]

namespace LiftArena.IntegrationTests;

/// <summary>
/// One PostgreSQL 17 container for the whole test run (same major version as production), migrated once with the
/// real "--mode migrate" code path, plus the API running in memory against it.
/// </summary>
public sealed class DatabaseFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    public ApiFactory Api { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        Api = new ApiFactory(ConnectionString);
        await Api.Services.GetRequiredService<MigrationRunner>().RunAsync(CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        if (Api is not null)
        {
            await Api.DisposeAsync();
        }

        await _container.DisposeAsync();
    }
}

/// <summary>The real Program, in memory, in the Development environment (so demo gyms are seeded).</summary>
public sealed class ApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Database", connectionString);
    }
}
