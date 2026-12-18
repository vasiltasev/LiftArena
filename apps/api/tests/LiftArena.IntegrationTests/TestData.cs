using Npgsql;

namespace LiftArena.IntegrationTests;

/// <summary>Arranges rows with the superuser connection (bypasses RLS), as an admin script would.</summary>
internal static class TestData
{
    public sealed record Member(Guid GymId, Guid UserId, Guid GymUserId);

    public static async Task<Guid> CreateGymAsync(string adminConnectionString)
    {
        var gymId = Guid.CreateVersion7();
        await ExecuteAsync(
            adminConnectionString,
            """
            INSERT INTO tenancy.gyms (id, slug, name, status, created_at, updated_at)
            VALUES ($1, $2, 'Test gym', 'Active', now(), now())
            """,
            gymId,
            $"test-{gymId:N}");
        return gymId;
    }

    public static async Task<Member> AddPersonAsync(
        string adminConnectionString, Guid gymId, string status = "Active", params string[] roles)
    {
        var userId = Guid.CreateVersion7();
        var gymUserId = Guid.CreateVersion7();
        await ExecuteAsync(
            adminConnectionString,
            """
            INSERT INTO tenancy.gym_users (id, gym_id, user_id, status, joined_at, created_at, updated_at)
            VALUES ($1, $2, $3, $4, now(), now(), now())
            """,
            gymUserId,
            gymId,
            userId,
            status);

        foreach (var role in roles)
        {
            await ExecuteAsync(
                adminConnectionString,
                "INSERT INTO tenancy.gym_user_roles (gym_user_id, gym_id, role, created_at, updated_at) VALUES ($1, $2, $3, now(), now())",
                gymUserId,
                gymId,
                role);
        }

        return new Member(gymId, userId, gymUserId);
    }

    /// <summary>Assigns a staff member to a location (StaffLocation).</summary>
    public static Task AssignLocationAsync(string adminConnectionString, Guid gymId, Guid gymUserId, Guid locationId) =>
        ExecuteAsync(
            adminConnectionString,
            "INSERT INTO tenancy.staff_locations (gym_user_id, gym_id, location_id, created_at, updated_at) VALUES ($1, $2, $3, now(), now())",
            gymUserId,
            gymId,
            locationId);

    /// <summary>Puts an existing user (e.g. one registered through the API) into a gym.</summary>
    public static async Task<Guid> AddUserToGymAsync(
        string adminConnectionString, Guid gymId, Guid userId, string status, string? notes, params string[] roles)
    {
        var gymUserId = Guid.CreateVersion7();
        await ExecuteAsync(
            adminConnectionString,
            """
            INSERT INTO tenancy.gym_users (id, gym_id, user_id, status, notes, joined_at, created_at, updated_at)
            VALUES ($1, $2, $3, $4, $5, now(), now(), now())
            """,
            gymUserId,
            gymId,
            userId,
            status,
            (object?)notes ?? DBNull.Value);

        foreach (var role in roles)
        {
            await ExecuteAsync(
                adminConnectionString,
                "INSERT INTO tenancy.gym_user_roles (gym_user_id, gym_id, role, created_at, updated_at) VALUES ($1, $2, $3, now(), now())",
                gymUserId,
                gymId,
                role);
        }

        return gymUserId;
    }

    /// <summary>
    /// Replaces a location's opening hours as <paramref name="client"/>, with the location's current version as If-Match
    /// (#205: location edits are optimistic-concurrency checked). The version is read as the admin, so refusals (403 / 404)
    /// still come from the endpoint itself.
    /// </summary>
    public static async Task<HttpResponseMessage> PutLocationHoursAsync(
        string connectionString, HttpClient client, Guid gymId, Guid locationId, object body, CancellationToken cancellationToken)
    {
        var version = await ScalarAsync<long?>(connectionString, "SELECT xmin::text::bigint FROM tenancy.locations WHERE id = $1", locationId) ?? 0;
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/gyms/{gymId}/locations/{locationId}/hours")
        {
            Content = System.Net.Http.Json.JsonContent.Create(body),
        };
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        return await client.SendAsync(request, cancellationToken);
    }

    public static async Task ExecuteAsync(string connectionString, string sql, params object[] values)
    {
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await using var command = dataSource.CreateCommand(sql);
        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = value });
        }

        await command.ExecuteNonQueryAsync();
    }

    public static async Task<T> ScalarAsync<T>(string connectionString, string sql, params object[] values)
    {
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await using var command = dataSource.CreateCommand(sql);
        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = value });
        }

        return (T)(await command.ExecuteScalarAsync())!;
    }
}
