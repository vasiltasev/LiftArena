using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LiftArena.IntegrationTests;

/// <summary>
/// Tests what <see cref="ModuleDbContext"/> gives every module (audit columns, xmin concurrency, enums as text,
/// Money as bigint), using a small probe entity in its own schema so no module's data is involved.
/// </summary>
public sealed class PersistenceConventionTests(DatabaseFixture fixture) : IAsyncLifetime, IDisposable
{
    private readonly MutableClock _clock = new(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
    private ServiceProvider _services = null!;
    private NpgsqlDataSource _dataSource = null!;

    public async ValueTask InitializeAsync()
    {
        _dataSource = NpgsqlDataSource.Create(fixture.AdminConnectionString);
        _services = new ServiceCollection()
            .AddSingleton<TimeProvider>(_clock)
            .AddSingleton(_dataSource)
            .AddModuleDbContext<ProbeDbContext>(ProbeDbContext.SchemaName)
            .BuildServiceProvider();

        await using var db = NewContext();
        await db.Database.ExecuteSqlRawAsync("DROP SCHEMA IF EXISTS probe CASCADE");
        await db.Database.ExecuteSqlRawAsync(db.Database.GenerateCreateScript());
    }

    [Fact]
    public async Task Audit_columns_are_filled_on_insert_and_update()
    {
        var probe = new Probe("first", ProbeStatus.Active, new Money(199_000, "MKD"));
        await using (var db = NewContext())
        {
            db.Probes.Add(probe);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var created = _clock.GetUtcNow();
        _clock.Advance(TimeSpan.FromMinutes(5));

        await using (var db = NewContext())
        {
            var loaded = await db.Probes.SingleAsync(p => p.Id == probe.Id, TestContext.Current.CancellationToken);
            loaded.CreatedAt.ShouldBe(created);
            loaded.UpdatedAt.ShouldBe(created);
            loaded.CreatedBy.ShouldBeNull();

            loaded.Rename("second");
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using (var db = NewContext())
        {
            var updated = await db.Probes.SingleAsync(p => p.Id == probe.Id, TestContext.Current.CancellationToken);
            updated.CreatedAt.ShouldBe(created);
            updated.UpdatedAt.ShouldBe(_clock.GetUtcNow());
        }
    }

    [Fact]
    public async Task Enums_are_text_and_money_is_bigint_minor_units()
    {
        await using (var db = NewContext())
        {
            db.Probes.Add(new Probe("money", ProbeStatus.Paused, new Money(199_000, "MKD")));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var command = _dataSource.CreateCommand(
            "SELECT status, price_amount, price_currency, pg_typeof(price_amount)::text FROM probe.probes");
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        (await reader.ReadAsync(TestContext.Current.CancellationToken)).ShouldBeTrue();

        reader.GetString(0).ShouldBe("Paused");
        reader.GetInt64(1).ShouldBe(199_000);
        reader.GetString(2).ShouldBe("MKD");
        reader.GetString(3).ShouldBe("bigint");
    }

    [Fact]
    public async Task Saving_a_stale_copy_throws_a_concurrency_exception()
    {
        var probe = new Probe("original", ProbeStatus.Active, new Money(100, "MKD"));
        await using (var db = NewContext())
        {
            db.Probes.Add(probe);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        // Two people open the same form...
        await using var alice = NewContext();
        await using var bob = NewContext();
        var aliceCopy = await alice.Probes.SingleAsync(p => p.Id == probe.Id, TestContext.Current.CancellationToken);
        var bobCopy = await bob.Probes.SingleAsync(p => p.Id == probe.Id, TestContext.Current.CancellationToken);
        aliceCopy.Version.ShouldNotBe(0u);

        // ...Alice saves first, so xmin changes; Bob's save must not silently overwrite her change.
        aliceCopy.Rename("alice");
        await alice.SaveChangesAsync(TestContext.Current.CancellationToken);

        bobCopy.Rename("bob");
        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => bob.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Tenant_query_filter_returns_only_the_current_gyms_rows()
    {
        // Superuser connection: RLS doesn't apply, so this tests the EF filter (layer 1) on its own. New contexts per
        // gym also prove the cached model reads each context's current gym, not the first one's.
        var gymA = Guid.CreateVersion7();
        var gymB = Guid.CreateVersion7();
        await using (var db = NewContext())
        {
            db.TenantProbes.AddRange(new TenantProbe(gymA), new TenantProbe(gymA), new TenantProbe(gymB));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        (await CountTenantProbesAsync(gymA)).ShouldBe(2);
        (await CountTenantProbesAsync(gymB)).ShouldBe(1);
        (await CountTenantProbesAsync(null)).ShouldBe(0); // no gym selected → nothing, never everything
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public void Dispose()
    {
        _services.Dispose();
        _dataSource.Dispose();
    }

    private ProbeDbContext NewContext(Guid? gymId = null)
    {
        var scope = _services.CreateScope().ServiceProvider;
        if (gymId is { } id)
        {
            scope.GetRequiredService<TenantContext>().SelectGym(id);
        }

        return scope.GetRequiredService<ProbeDbContext>();
    }

    private async Task<int> CountTenantProbesAsync(Guid? gymId)
    {
        await using var db = NewContext(gymId);
        return await db.TenantProbes.CountAsync(TestContext.Current.CancellationToken);
    }
}

public enum ProbeStatus
{
    Active,
    Paused,
}

public sealed class Probe : Entity, IVersioned, INotTenantScoped
{
    public Probe(string name, ProbeStatus status, Money price)
    {
        Name = name;
        Status = status;
        Price = price;
    }

    private Probe()
    {
        Name = null!;
    }

    public string Name { get; private set; }

    public ProbeStatus Status { get; private set; }

    public Money Price { get; private set; }

    public uint Version { get; private set; }

    public void Rename(string name) => Name = name;
}

public sealed class TenantProbe(Guid gymId) : Entity, ITenantScoped
{
    public Guid GymId { get; private set; } = gymId;
}

public sealed class ProbeDbContext(DbContextOptions<ProbeDbContext> options, ITenantContext tenant)
    : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "probe";

    public DbSet<Probe> Probes => Set<Probe>();

    public DbSet<TenantProbe> TenantProbes => Set<TenantProbe>();

    protected override string Schema => SchemaName;
}

internal sealed class ProbeConfiguration : IEntityTypeConfiguration<Probe>
{
    public void Configure(EntityTypeBuilder<Probe> builder)
    {
        builder.ToTable("probes"); // Price (Money) is mapped by ModuleDbContext, nothing to configure here
    }
}

internal sealed class TenantProbeConfiguration : IEntityTypeConfiguration<TenantProbe>
{
    public void Configure(EntityTypeBuilder<TenantProbe> builder) => builder.ToTable("tenant_probes");
}

/// <summary>A clock the test moves by hand.</summary>
internal sealed class MutableClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
