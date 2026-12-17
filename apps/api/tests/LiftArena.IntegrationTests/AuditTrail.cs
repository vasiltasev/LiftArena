using System.Text.Json;
using Npgsql;

namespace LiftArena.IntegrationTests;

/// <summary>Reads a gym's audit entries straight from the database (superuser), for tests of the actions that write them.</summary>
internal static class AuditTrail
{
    public sealed record Row(
        string Action, Guid? EntityId, JsonElement? Before, JsonElement? After, string? Reason,
        Guid? ActorGymUserId, Guid? SubjectGymUserId, Guid? LocationId, bool OwnerOnly);

    public static async Task<List<Row>> OfAsync(string adminConnectionString, Guid gymId, string? action = null)
    {
        await using var dataSource = NpgsqlDataSource.Create(adminConnectionString);
        await using var command = dataSource.CreateCommand(
            """
            SELECT action, entity_id, before::text, after::text, reason, actor_gym_user_id, subject_gym_user_id, location_id, owner_only
            FROM audit.audit_log_entries
            WHERE gym_id = $1 AND ($2::text IS NULL OR action = $2)
            ORDER BY id
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = gymId });
        command.Parameters.Add(new NpgsqlParameter { Value = (object?)action ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text });

        var rows = new List<Row>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            rows.Add(new Row(
                reader.GetString(0),
                reader.IsDBNull(1) ? null : reader.GetGuid(1),
                Json(reader, 2),
                Json(reader, 3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetGuid(5),
                reader.IsDBNull(6) ? null : reader.GetGuid(6),
                reader.IsDBNull(7) ? null : reader.GetGuid(7),
                reader.GetBoolean(8)));
        }

        return rows;
    }

    /// <summary>The one entry of an action (fails if there are none or several).</summary>
    public static async Task<Row> SingleAsync(string adminConnectionString, Guid gymId, string action)
    {
        var rows = await OfAsync(adminConnectionString, gymId, action);
        rows.Count.ShouldBe(1, $"expected one {action} entry");
        return rows[0];
    }

    private static JsonElement? Json(NpgsqlDataReader reader, int column)
    {
        if (reader.IsDBNull(column))
        {
            return null;
        }

        using var document = JsonDocument.Parse(reader.GetString(column));
        return document.RootElement.Clone();
    }
}
