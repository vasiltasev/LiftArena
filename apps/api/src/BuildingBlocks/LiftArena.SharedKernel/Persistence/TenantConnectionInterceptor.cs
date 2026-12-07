using System.Data.Common;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace LiftArena.SharedKernel.Persistence;

/// <summary>
/// Layer 2 of tenant isolation (ADR 0002): tells Postgres the current gym, which row-level security policies read.
/// EF runs most queries without a transaction, so a per-transaction setting would vanish after one statement; instead
/// the session setting is written every time EF opens a connection. That is safe with connection pooling because it is
/// overwritten on every open, with '' when there is no gym (policies treat '' as "no rows").
/// </summary>
internal sealed class TenantConnectionInterceptor(ITenantContext tenant) : DbConnectionInterceptor
{
    private const string Sql = "SELECT set_config('app.current_gym_id', @gym, false)";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = CreateCommand(connection);
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await using var command = CreateCommand(connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private DbCommand CreateCommand(DbConnection connection)
    {
        var command = connection.CreateCommand();
        command.CommandText = Sql;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "gym";
        parameter.Value = tenant.GymId?.ToString() ?? string.Empty;
        command.Parameters.Add(parameter);
        return command;
    }
}
