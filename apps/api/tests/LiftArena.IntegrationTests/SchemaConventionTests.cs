using LiftArena.SharedKernel.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LiftArena.IntegrationTests;

/// <summary>
/// The conventions from docs/diagrams/erd.md, checked against the real migrated schema of every module, so a new
/// table that breaks them fails the build instead of a code review.
/// </summary>
public class SchemaConventionTests(DatabaseFixture fixture)
{
    [Fact]
    public async Task Moments_in_time_are_timestamptz()
    {
        var wrong = (await Columns())
            .Where(c => c.Column.EndsWith("_at", StringComparison.Ordinal) || c.Column.EndsWith("_at_utc", StringComparison.Ordinal))
            .Where(c => c.Type != "timestamp with time zone")
            .ToList();

        wrong.ShouldBeEmpty(Describe(wrong));
    }

    [Fact]
    public async Task Ids_are_uuid()
    {
        var wrong = (await Columns())
            .Where(c => c.Column == "id" || c.Column.EndsWith("_id", StringComparison.Ordinal))
            .Where(c => c.Type != "uuid")
            .ToList();

        wrong.ShouldBeEmpty(Describe(wrong));
    }

    [Fact]
    public async Task No_floating_point_decimal_or_local_timestamp_columns()
    {
        // Money is bigint minor units; moments are timestamptz. These types would mean a mistake.
        string[] banned = ["numeric", "real", "double precision", "money", "timestamp without time zone"];
        var wrong = (await Columns()).Where(c => banned.Contains(c.Type)).ToList();

        wrong.ShouldBeEmpty(Describe(wrong));
    }

    [Fact]
    public async Task Every_table_has_audit_columns()
    {
        var columns = await Columns();
        var missing = columns
            .Where(c => !MessagingTables.Contains(c.Table)) // own timestamps (occurred_at, received_at, processed_at)
            .Where(c => c.Table != "audit_log_entries") // append-only: occurred_at + actor, never updated
            .GroupBy(c => $"{c.Schema}.{c.Table}")
            .SelectMany(table => new[] { "created_at", "updated_at", "created_by" }
                .Where(audit => table.All(c => c.Column != audit))
                .Select(audit => $"{table.Key}.{audit}"))
            .ToList();

        missing.ShouldBeEmpty();
    }

    /// <summary>Outbox / inbox / idempotency tables every module gets from ModuleDbContext: system rows, not business data.</summary>
    private static readonly HashSet<string> MessagingTables = ["outbox_messages", "outbox_consumers", "inbox_messages", "idempotency_keys"];

    private sealed record ColumnInfo(string Schema, string Table, string Column, string Type);

    private static string Describe(IEnumerable<ColumnInfo> columns) =>
        string.Join(", ", columns.Select(c => $"{c.Schema}.{c.Table}.{c.Column} ({c.Type})"));

    private async Task<List<ColumnInfo>> Columns()
    {
        var schemas = fixture.Api.Services.GetServices<IModuleDatabase>().Select(m => m.Schema).ToArray();
        schemas.ShouldNotBeEmpty();

        await using var dataSource = NpgsqlDataSource.Create(fixture.AdminConnectionString);
        await using var command = dataSource.CreateCommand(
            """
            SELECT table_schema, table_name, column_name, data_type
            FROM information_schema.columns
            WHERE table_schema = ANY($1) AND table_name NOT LIKE '\_\_ef%'
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = schemas });

        var result = new List<ColumnInfo>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            result.Add(new ColumnInfo(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
        }

        result.ShouldNotBeEmpty();
        return result;
    }
}
