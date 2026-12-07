using Npgsql;

namespace LiftArena.IntegrationTests;

/// <summary>
/// Layer 2 alone: raw SQL as the app role, with no EF query filter involved. This is the "forgotten WHERE" or
/// hand-written query that RLS exists to catch.
/// </summary>
public class RowLevelSecurityTests(DatabaseFixture fixture)
{
    [Fact]
    public async Task App_role_sees_no_tenant_rows_without_a_gym()
    {
        var gym = await TestData.CreateGymAsync(fixture.AdminConnectionString);
        await TestData.AddPersonAsync(fixture.AdminConnectionString, gym, roles: ["Member"]);

        (await CountGymUsersAsAppAsync(currentGym: null)).ShouldBe(0);
        (await CountGymUsersAsAppAsync(currentGym: string.Empty)).ShouldBe(0);
    }

    [Fact]
    public async Task App_role_sees_only_the_current_gyms_rows()
    {
        var gymA = await TestData.CreateGymAsync(fixture.AdminConnectionString);
        var gymB = await TestData.CreateGymAsync(fixture.AdminConnectionString);
        await TestData.AddPersonAsync(fixture.AdminConnectionString, gymA, roles: ["Member"]);
        await TestData.AddPersonAsync(fixture.AdminConnectionString, gymA, roles: ["Member"]);
        await TestData.AddPersonAsync(fixture.AdminConnectionString, gymB, roles: ["Member"]);

        // No WHERE clause at all: only RLS stands between gym A and gym B.
        (await CountGymUsersAsAppAsync(gymA.ToString())).ShouldBe(2);
        (await CountGymUsersAsAppAsync(gymB.ToString())).ShouldBe(1);
    }

    [Fact]
    public async Task App_role_cannot_write_a_row_into_another_gym()
    {
        var gymA = await TestData.CreateGymAsync(fixture.AdminConnectionString);
        var gymB = await TestData.CreateGymAsync(fixture.AdminConnectionString);

        await using var connection = await OpenAsAppAsync(gymA.ToString());
        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO tenancy.gym_users (id, gym_id, user_id, status, joined_at, created_at, updated_at)
            VALUES (gen_random_uuid(), $1, gen_random_uuid(), 'Active', now(), now(), now())
            """,
            connection);
        insert.Parameters.Add(new NpgsqlParameter { Value = gymB });

        var error = await Should.ThrowAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));
        error.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege); // "new row violates row-level security policy"
    }

    private async Task<long> CountGymUsersAsAppAsync(string? currentGym)
    {
        await using var connection = await OpenAsAppAsync(currentGym);
        await using var count = new NpgsqlCommand("SELECT count(*) FROM tenancy.gym_users", connection);
        return (long)(await count.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    private async Task<NpgsqlConnection> OpenAsAppAsync(string? currentGym)
    {
        var connection = new NpgsqlConnection(fixture.AppConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        if (currentGym is not null)
        {
            await using var set = new NpgsqlCommand("SELECT set_config('app.current_gym_id', $1, false)", connection);
            set.Parameters.Add(new NpgsqlParameter { Value = currentGym });
            await set.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        return connection;
    }
}
