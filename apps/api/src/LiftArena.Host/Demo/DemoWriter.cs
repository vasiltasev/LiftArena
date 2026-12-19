using System.Globalization;
using System.Reflection;
using System.Text;
using LiftArena.SharedKernel.Domain;
using Npgsql;
using NpgsqlTypes;

namespace LiftArena.Host.Demo;

/// <summary>A value written to a jsonb column.</summary>
internal sealed record Json(string Value);

/// <summary>
/// Writes demo rows straight into the module schemas (#206), like a SQL fixture: the rows are made by
/// <see cref="DemoGymBuilder"/> with every count kept consistent (booked places, allowance usage, stock, cash), so the
/// app reads them exactly like rows it wrote itself. Runs with the migrations role, which owns the tables.
/// <para>
/// A row is an anonymous object: property names become snake_case columns (<c>ClassSessionId</c> → class_session_id),
/// <see cref="Money"/> becomes the two columns <c>x_amount</c> / <c>x_currency</c>, and audit columns the table has are
/// filled from <c>CreatedAt</c> (or "now"). Rows are inserted in the order they were added, so parents go first.
/// </para>
/// </summary>
internal sealed class DemoWriter(NpgsqlConnection connection, DateTimeOffset now)
{
    private const int BatchSize = 400;
    private readonly List<(string Table, IReadOnlyList<(string Column, object? Value)> Values)> _rows = [];
    private Dictionary<string, HashSet<string>> _columns = [];

    public int Count => _rows.Count;

    public async Task LoadColumnsAsync(CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT table_schema || '.' || table_name, column_name FROM information_schema.columns WHERE table_schema NOT IN ('pg_catalog', 'information_schema')",
            connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var columns = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        while (await reader.ReadAsync(cancellationToken))
        {
            var table = reader.GetString(0);
            if (!columns.TryGetValue(table, out var set))
            {
                columns[table] = set = new HashSet<string>(StringComparer.Ordinal);
            }

            set.Add(reader.GetString(1));
        }

        _columns = columns;
    }

    public void Add(string table, object row)
    {
        if (!_columns.TryGetValue(table, out var columns))
        {
            throw new InvalidOperationException($"Demo data: no table {table}.");
        }

        var values = new List<(string, object?)>();
        DateTimeOffset? createdAt = null;
        foreach (var property in row.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var value = property.GetValue(row);
            var column = SnakeCase(property.Name);
            if (value is Money money)
            {
                values.Add(($"{column}_amount", money.Amount));
                values.Add(($"{column}_currency", money.Currency));
                continue;
            }

            if (column == "created_at")
            {
                createdAt = (DateTimeOffset)value!;
            }

            values.Add((column, value));
        }

        foreach (var (column, _) in values)
        {
            if (!columns.Contains(column))
            {
                throw new InvalidOperationException($"Demo data: {table} has no column {column}.");
            }
        }

        var stamp = createdAt ?? now;
        if (columns.Contains("created_at") && createdAt is null)
        {
            values.Add(("created_at", stamp));
        }

        if (columns.Contains("updated_at") && values.All(v => v.Item1 != "updated_at"))
        {
            values.Add(("updated_at", stamp));
        }

        _rows.Add((table, values));
    }

    public async Task FlushAsync(NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        for (var start = 0; start < _rows.Count; start += BatchSize)
        {
            await using var batch = new NpgsqlBatch(connection, transaction);
            foreach (var (table, values) in _rows.Skip(start).Take(BatchSize))
            {
                var command = new NpgsqlBatchCommand(
                    $"INSERT INTO {table} ({string.Join(", ", values.Select(v => $"\"{v.Column}\""))}) VALUES ({string.Join(", ", values.Select((_, i) => $"${i + 1}"))})");
                foreach (var (_, value) in values)
                {
                    command.Parameters.Add(Parameter(value));
                }

                batch.BatchCommands.Add(command);
            }

            await batch.ExecuteNonQueryAsync(cancellationToken);
        }

        _rows.Clear();
    }

    /// <summary>
    /// Deletes every row of these gyms in every schema (tables with gym_id or tenant_gym_id), then the gyms. Child tables
    /// must go before their parents; instead of hard-coding the order, each pass deletes what it can and retries the rest.
    /// </summary>
    public async Task DeleteGymsAsync(Guid[] gymIds, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        var tables = _columns
            .Where(t => !t.Key.StartsWith("hangfire.", StringComparison.Ordinal) && (t.Value.Contains("gym_id") || t.Value.Contains("tenant_gym_id") || t.Value.Contains("device_gym_id")))
            .Select(t => (Table: t.Key, Column: t.Value.Contains("gym_id") ? "gym_id" : t.Value.Contains("tenant_gym_id") ? "tenant_gym_id" : "device_gym_id"))
            .ToList();
        tables.Add(("tenancy.gyms", "id"));

        // Rows without a gym column of their own that point at gym rows.
        string[] first =
        [
            "DELETE FROM notifications.notification_deliveries WHERE notification_id IN (SELECT id FROM notifications.notifications WHERE tenant_gym_id = ANY($1))",
            "DELETE FROM training.workout_sets WHERE workout_exercise_id IN (SELECT we.id FROM training.workout_exercises we JOIN training.workouts w ON w.id = we.workout_id WHERE w.tenant_gym_id = ANY($1))",
            "DELETE FROM training.workout_exercises WHERE workout_id IN (SELECT id FROM training.workouts WHERE tenant_gym_id = ANY($1))",
        ];
        foreach (var sql in first)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            command.Parameters.Add(new NpgsqlParameter { Value = gymIds });
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        for (var pass = 0; tables.Count > 0; pass++)
        {
            if (pass > 20)
            {
                throw new InvalidOperationException($"Demo data: couldn't empty {string.Join(", ", tables.Select(t => t.Table))}.");
            }

            var left = new List<(string, string)>();
            foreach (var (table, column) in tables)
            {
                await using var savepoint = new NpgsqlCommand("SAVEPOINT demo_delete", connection, transaction);
                await savepoint.ExecuteNonQueryAsync(cancellationToken);
                try
                {
                    await using var delete = new NpgsqlCommand($"DELETE FROM {table} WHERE \"{column}\" = ANY($1)", connection, transaction);
                    delete.Parameters.Add(new NpgsqlParameter { Value = gymIds });
                    await delete.ExecuteNonQueryAsync(cancellationToken);
                    await using var release = new NpgsqlCommand("RELEASE SAVEPOINT demo_delete", connection, transaction);
                    await release.ExecuteNonQueryAsync(cancellationToken);
                }
                catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation)
                {
                    await using var rollback = new NpgsqlCommand("ROLLBACK TO SAVEPOINT demo_delete", connection, transaction);
                    await rollback.ExecuteNonQueryAsync(cancellationToken);
                    left.Add((table, column));
                }
            }

            tables = left;
        }
    }

    /// <summary>A person's own rows (workouts, exercises, notifications): not gym rows, so deleted by person.</summary>
    public async Task DeletePeopleRowsAsync(Guid[] userIds, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        string[] statements =
        [
            "DELETE FROM training.workout_sets WHERE workout_exercise_id IN (SELECT we.id FROM training.workout_exercises we JOIN training.workouts w ON w.id = we.workout_id WHERE w.user_id = ANY($1))",
            "DELETE FROM training.workout_exercises WHERE workout_id IN (SELECT id FROM training.workouts WHERE user_id = ANY($1))",
            "DELETE FROM training.workouts WHERE user_id = ANY($1)",
            "DELETE FROM training.exercises WHERE user_id = ANY($1)",
            "DELETE FROM training.body_measurements WHERE user_id = ANY($1)",
            "DELETE FROM notifications.notification_deliveries WHERE notification_id IN (SELECT id FROM notifications.notifications WHERE user_id = ANY($1))",
            "DELETE FROM notifications.notifications WHERE user_id = ANY($1)",
            "DELETE FROM notifications.notification_preferences WHERE user_id = ANY($1)",
        ];
        foreach (var sql in statements)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            command.Parameters.Add(new NpgsqlParameter { Value = userIds });
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static NpgsqlParameter Parameter(object? value) => value switch
    {
        null => new NpgsqlParameter { Value = DBNull.Value },
        Json json => new NpgsqlParameter { Value = json.Value, NpgsqlDbType = NpgsqlDbType.Jsonb },
        DateTimeOffset at => new NpgsqlParameter { Value = at.ToUniversalTime() },
        _ => new NpgsqlParameter { Value = value },
    };

    private static string SnakeCase(string name)
    {
        var builder = new StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c) && i > 0)
            {
                builder.Append('_');
            }

            builder.Append(char.ToLower(c, CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }
}
