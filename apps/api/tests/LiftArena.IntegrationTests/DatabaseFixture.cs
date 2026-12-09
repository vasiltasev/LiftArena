using LiftArena.Host.Persistence;
using LiftArena.SharedKernel.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.Azurite;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(LiftArena.IntegrationTests.DatabaseFixture))]

namespace LiftArena.IntegrationTests;

/// <summary>
/// One PostgreSQL 17 container for the whole run (same major version as production). Migrated once by the real
/// "--mode migrate" code as the container's superuser (like the migrations role), then the API runs in memory as the
/// restricted app role, so row-level security is really in force during the tests.
/// </summary>
public sealed class DatabaseFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").Build();

    /// <summary>Azure Blob emulator for uploads (profile photos), same image as Docker Compose.</summary>
    private readonly AzuriteContainer _storage = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.38.0").Build();

    public string StorageConnectionString => _storage.GetConnectionString();

    /// <summary>Superuser: bypasses RLS. Tests use it to arrange data across gyms.</summary>
    public string AdminConnectionString => _container.GetConnectionString();

    /// <summary>The app role; migrate mode (Development) gives it this connection string's password.</summary>
    public string AppConnectionString => new NpgsqlConnectionStringBuilder(AdminConnectionString)
    {
        Username = DatabaseRoles.App,
        Password = DatabaseRoles.App,
    }.ConnectionString;

    public ApiFactory Api { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_container.StartAsync(), _storage.StartAsync());

        await using (var migrator = new ApiFactory(AppConnectionString, AdminConnectionString, StorageConnectionString, mode: "migrate"))
        {
            await migrator.Services.GetRequiredService<MigrationRunner>().RunAsync(CancellationToken.None);
        }

        // Build the in-memory API now, once: tests run in parallel, and two hosts starting at the same moment would
        // race on Serilog's static bootstrap logger.
        Api = new ApiFactory(AppConnectionString, AdminConnectionString, StorageConnectionString);
        _ = Api.Services;
    }

    public async ValueTask DisposeAsync()
    {
        if (Api is not null)
        {
            await Api.DisposeAsync();
        }

        await _container.DisposeAsync();
        await _storage.DisposeAsync();
    }
}

/// <summary>The real Program, in memory, in Development, with a test-only login (header X-Test-User).</summary>
public sealed class ApiFactory(
    string databaseConnectionString, string migrationsConnectionString, string storageConnectionString, string mode = "api")
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("mode", mode);
        builder.UseSetting("ConnectionStrings:Database", databaseConnectionString);
        builder.UseSetting("ConnectionStrings:Migrations", migrationsConnectionString);
        builder.UseSetting("Storage:ConnectionString", storageConnectionString);

        // No background polling or Hangfire server in tests: tests run the processors and the worker themselves, so
        // nothing handles messages behind their back.
        builder.UseSetting("Messaging:PollingEnabled", "false");
        builder.UseSetting("Jobs:ServerEnabled", "false");

        // Every test request comes from the same (empty) IP, so the real limits would trip across tests; one test
        // checks the limits with its own low settings.
        foreach (var policy in new[] { "auth-login", "auth-register", "auth-email", "invitations" })
        {
            builder.UseSetting($"RateLimits:{policy}:PermitLimit", "100000");
        }

        builder.ConfigureTestServices(services => services
            .AddAuthentication(TestLogin.SchemeName)
            .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, TestLogin>(TestLogin.SchemeName, _ => { }));
    }

    /// <summary>A client signed in as the given user (or anonymous).</summary>
    public HttpClient ClientFor(Guid? userId)
    {
        var client = CreateClient();
        if (userId is { } id)
        {
            client.DefaultRequestHeaders.Add(TestLogin.Header, id.ToString());
        }

        return client;
    }
}
