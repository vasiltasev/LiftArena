using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Notifications.Email.Sending;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Storage;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LiftArena.IntegrationTests;

/// <summary>#20 over HTTP with real JWTs: profile, password change, photo upload to Azurite, /me/gyms under RLS, deletion.</summary>
[Collection(OutboxCollection.Name)]
public sealed class ProfileTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private const string Password = "correct horse battery";
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x02, 0x03];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48];

    private readonly CapturingSender _emails = new();
    private WebApplicationFactory<Program> _api = null!;
    private HttpClient _client = null!;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _api = fixture.Api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(_emails);
            services.AddTransient<IEmailSender>(sp => sp.GetRequiredService<CapturingSender>());
        }));
        _client = _api.CreateClient();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Profile_can_be_read_and_partly_edited()
    {
        var me = await NewAccountAsync();

        var profile = await GetJsonAsync(me, "/api/v1/me");
        profile.GetProperty("firstName").GetString().ShouldBe("Ana");
        profile.GetProperty("emergencyContactName").GetString().ShouldBe("Marko");

        // Emergency contact name and phone are cleared together (#76: one without the other is refused).
        var patched = await SendAsync(
            me, HttpMethod.Patch, "/api/v1/me", new { firstName = "Marija", preferredLanguage = "en", emergencyContactName = "", emergencyContactPhone = "" });
        patched.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await patched.Content.ReadFromJsonAsync<JsonElement>(Ct);
        body.GetProperty("firstName").GetString().ShouldBe("Marija");
        body.GetProperty("lastName").GetString().ShouldBe("Petrovska", "fields not sent stay as they were");
        body.GetProperty("preferredLanguage").GetString().ShouldBe("en");
        body.GetProperty("emergencyContactName").ValueKind.ShouldBe(JsonValueKind.Null, "an empty string clears it");
        body.GetProperty("emergencyContactPhone").ValueKind.ShouldBe(JsonValueKind.Null);

        (await SendAsync(me, HttpMethod.Patch, "/api/v1/me", new { phoneNumber = "070123456" }))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
    }

    [Fact]
    public async Task Changing_the_password_needs_the_current_one_and_logs_out_other_devices()
    {
        var email = await RegisterConfirmedAsync();
        var thisDevice = await LoginAsync(email, Password, "this");
        var otherDevice = await LoginAsync(email, Password, "other");

        (await SendAsync(thisDevice, HttpMethod.Post, "/api/v1/me/change-password", new { currentPassword = "wrong one!", newPassword = "a new passphrase" }))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "identity.wrong_password");
        (await SendAsync(thisDevice, HttpMethod.Post, "/api/v1/me/change-password", new { currentPassword = Password, newPassword = "a new passphrase" }))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await RefreshAsync(otherDevice)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await RefreshAsync(thisDevice)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await LoginAsync(email, "a new passphrase", "again");
    }

    [Fact]
    public async Task A_photo_is_uploaded_straight_to_storage_checked_and_replacing_it_deletes_the_old_one()
    {
        var me = await NewAccountAsync();

        var files = _api.Services.GetRequiredService<IFileStorage>();
        var (first, _) = await UploadAsync(me, Jpeg);
        var set = await SendAsync(me, HttpMethod.Post, "/api/v1/me/photo", new { fileName = first });
        set.StatusCode.ShouldBe(HttpStatusCode.OK);
        var photoUrl = (await set.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("photoUrl").GetString()!;
        using (var plain = new HttpClient())
        {
            using var photo = await plain.GetAsync(photoUrl, Ct);
            (await photo.Content.ReadAsByteArrayAsync(Ct)).ShouldBe(Jpeg); // the short-lived read link works
            photo.Content.Headers.ContentType!.MediaType.ShouldBe("image/jpeg", "the type the server detected");
            photo.Content.Headers.ContentDisposition!.DispositionType.ShouldBe("inline");
        }

        (await files.GetAsync(FileContainers.Uploads, first, Ct)).ShouldBeNull("the upload is copied away and deleted");
        var firstPhoto = await StoredPhotoAsync(me);
        firstPhoto.ShouldNotBe(first, "stored under a name no client had a link for");
        firstPhoto.ShouldEndWith(".jpg");

        var (second, _) = await UploadAsync(me, Png);
        (await SendAsync(me, HttpMethod.Post, "/api/v1/me/photo", new { fileName = second })).StatusCode.ShouldBe(HttpStatusCode.OK);
        var secondPhoto = await StoredPhotoAsync(me);

        (await files.GetAsync(PhotoContainer, firstPhoto, Ct)).ShouldBeNull("the replaced photo is deleted");
        (await files.GetAsync(PhotoContainer, secondPhoto, Ct)).ShouldNotBeNull();

        (await SendAsync(me, HttpMethod.Delete, "/api/v1/me/photo")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await files.GetAsync(PhotoContainer, secondPhoto, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task Rewriting_the_upload_after_it_was_accepted_changes_nothing()
    {
        var me = await NewAccountAsync();
        var (fileName, uploadUrl) = await UploadAsync(me, Jpeg);
        var set = await SendAsync(me, HttpMethod.Post, "/api/v1/me/photo", new { fileName });
        var photoUrl = (await set.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("photoUrl").GetString()!;

        // The upload link is still valid for a few minutes: write a web page to it, claiming to be HTML.
        using var plain = new HttpClient();
        using (var put = new HttpRequestMessage(HttpMethod.Put, uploadUrl) { Content = new StringContent("<script>alert(1)</script>", System.Text.Encoding.UTF8, "text/html") })
        {
            put.Headers.Add("x-ms-blob-type", "BlockBlob");
            await plain.SendAsync(put, Ct);
        }

        using var photo = await plain.GetAsync(photoUrl, Ct);
        (await photo.Content.ReadAsByteArrayAsync(Ct)).ShouldBe(Jpeg, "the shown photo is the copy that was checked");
        photo.Content.Headers.ContentType!.MediaType.ShouldBe("image/jpeg");
    }

    [Fact]
    public async Task Unconfirmed_uploads_are_cleaned_up_after_an_hour()
    {
        var me = await NewAccountAsync();
        var (fileName, _) = await UploadAsync(me, Jpeg);
        var files = _api.Services.GetRequiredService<IFileStorage>();

        // Not old enough yet.
        (await files.DeleteOlderThanAsync(FileContainers.Uploads, DateTimeOffset.UtcNow - FileContainers.UploadsKeptFor, Ct)).ShouldBe(0);
        (await files.GetAsync(FileContainers.Uploads, fileName, Ct)).ShouldNotBeNull();

        // As the job sees it an hour later (other tests' uploads in the shared container may go too).
        await files.DeleteOlderThanAsync(FileContainers.Uploads, DateTimeOffset.UtcNow.AddMinutes(1), Ct);
        (await files.GetAsync(FileContainers.Uploads, fileName, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task Upload_links_are_rate_limited_per_user()
    {
        await using var limited = _api.WithWebHostBuilder(b => b.UseSetting("RateLimits:uploads:PermitLimit", "2"));
        using var client = limited.CreateClient();
        var me = await NewAccountAsync();
        var someoneElse = await NewAccountAsync();

        HttpRequestMessage Link(Account account) => new(HttpMethod.Post, "/api/v1/me/photo/upload-url")
        {
            Headers = { Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", account.AccessToken) },
        };

        for (var i = 0; i < 2; i++)
        {
            using var request = Link(me);
            (await client.SendAsync(request, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (var third = Link(me))
        {
            (await client.SendAsync(third, Ct)).ShouldBeProblem(HttpStatusCode.TooManyRequests, "common.too_many_requests");
        }

        using (var other = Link(someoneElse))
        {
            (await client.SendAsync(other, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK, "another person (same IP) has their own limit");
        }
    }

    [Fact]
    public async Task Uploads_that_are_not_images_too_big_missing_or_someone_elses_are_refused()
    {
        var me = await NewAccountAsync();
        var files = _api.Services.GetRequiredService<IFileStorage>();

        var (text, _) = await UploadAsync(me, "not an image at all"u8.ToArray());
        (await SendAsync(me, HttpMethod.Post, "/api/v1/me/photo", new { fileName = text })).ShouldBeProblem(HttpStatusCode.BadRequest, "identity.photo_invalid");
        (await files.GetAsync(FileContainers.Uploads, text, Ct)).ShouldBeNull("rejected uploads are deleted");

        var (huge, _) = await UploadAsync(me, [.. Jpeg, .. new byte[2 * 1024 * 1024]]);
        (await SendAsync(me, HttpMethod.Post, "/api/v1/me/photo", new { fileName = huge })).ShouldBeProblem(HttpStatusCode.BadRequest, "identity.photo_invalid");

        (await SendAsync(me, HttpMethod.Post, "/api/v1/me/photo", new { fileName = $"{Guid.CreateVersion7()}/stolen" }))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "identity.photo_invalid");

        var other = await NewAccountAsync();
        var (theirs, _) = await UploadAsync(other, Jpeg);
        (await SendAsync(me, HttpMethod.Post, "/api/v1/me/photo", new { fileName = theirs })).ShouldBeProblem(HttpStatusCode.BadRequest, "identity.photo_invalid");
    }

    [Fact]
    public async Task My_gyms_lists_my_active_gyms_and_roles_and_the_database_shows_only_my_rows()
    {
        var me = await NewAccountAsync();
        var someoneElse = Guid.CreateVersion7();
        var gymA = await TestData.CreateGymAsync(fixture.AdminConnectionString);
        var gymB = await TestData.CreateGymAsync(fixture.AdminConnectionString);
        var left = await TestData.CreateGymAsync(fixture.AdminConnectionString);
        await TestData.AddUserToGymAsync(fixture.AdminConnectionString, gymA, me.UserId, "Active", null, "Owner", "Trainer");
        await TestData.AddUserToGymAsync(fixture.AdminConnectionString, gymB, me.UserId, "Active", null, "Member");
        await TestData.AddUserToGymAsync(fixture.AdminConnectionString, left, me.UserId, "Left", null, "Member");
        await TestData.AddUserToGymAsync(fixture.AdminConnectionString, gymA, someoneElse, "Active", null, "Member");

        var response = await SendAsync(me, HttpMethod.Get, "/api/v1/me/gyms");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var gyms = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).EnumerateArray().ToList();
        gyms.Select(g => g.GetProperty("gymId").GetGuid()).ShouldBe([gymA, gymB], ignoreOrder: true);
        gyms.Single(g => g.GetProperty("gymId").GetGuid() == gymA).GetProperty("roles").EnumerateArray()
            .Select(r => r.GetString()).ShouldBe(["Owner", "Trainer"]);

        // The database itself, as the restricted app role with no gym selected: only the current user's rows.
        (await CountOwnRowsAsync(me.UserId)).ShouldBe((3, 4)); // gym_users incl. the left gym; 4 roles
        (await CountOwnRowsAsync(someoneElse)).ShouldBe((1, 1));
        (await CountOwnRowsAsync(null)).ShouldBe((0, 0));
    }

    [Fact]
    public async Task Deleting_the_account_needs_the_password_is_refused_for_a_sole_owner_and_anonymizes_everywhere()
    {
        var email = await RegisterConfirmedAsync();
        var me = await LoginAsync(email, Password, "phone");
        var gym = await TestData.CreateGymAsync(fixture.AdminConnectionString);
        await TestData.AddUserToGymAsync(fixture.AdminConnectionString, gym, me.UserId, "Active", "Prefers mornings", "Owner");
        await DrainOutboxAsync(); // the confirmation email: one delivery log row with this address

        (await SendAsync(me, HttpMethod.Delete, "/api/v1/me", new { password = "wrong one!" }))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "identity.wrong_password");
        (await SendAsync(me, HttpMethod.Delete, "/api/v1/me", new { password = Password }))
            .ShouldBeProblem(HttpStatusCode.Conflict, "identity.sole_owner");

        await TestData.AddUserToGymAsync(fixture.AdminConnectionString, gym, Guid.CreateVersion7(), "Active", null, "Owner");
        (await SendAsync(me, HttpMethod.Delete, "/api/v1/me", new { password = Password })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await _client.PostAsJsonAsync("/api/v1/auth/login", new { Email = email, Password }, Ct))
            .ShouldBeProblem(HttpStatusCode.Unauthorized, "identity.invalid_credentials");
        (await RefreshAsync(me)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        await DrainOutboxAsync(); // UserDeleted → Tenancy and Notifications clean up their own data

        var user = await QueryRowAsync("SELECT email, first_name, deleted_at IS NOT NULL, password_hash IS NULL FROM identity.users WHERE id = $1", me.UserId);
        ((string)user[0]).ShouldStartWith("deleted-");
        user[1].ShouldBe("Deleted");
        user[2].ShouldBe(true);
        user[3].ShouldBe(true);

        var membership = await QueryRowAsync("SELECT status, notes FROM tenancy.gym_users WHERE user_id = $1", me.UserId);
        membership[0].ShouldBe("Left");
        membership[1].ShouldBe(DBNull.Value);

        (await QueryRowAsync("SELECT count(*) FROM notifications.email_messages WHERE recipient_user_id = $1 AND to_address = $2", me.UserId, email))[0]
            .ShouldBe(0L);
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
    }

    private sealed record Account(Guid UserId, string AccessToken, string RefreshToken);

    private async Task<Account> NewAccountAsync() => await LoginAsync(await RegisterConfirmedAsync(), Password, "test");

    private async Task<string> RegisterConfirmedAsync()
    {
        var email = $"user-{Guid.NewGuid():N}@example.com";
        (await _client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new
            {
                email, password = Password, firstName = "Ana", lastName = "Petrovska", phoneNumber = "+38970123456",
                dateOfBirth = "1995-04-12", gender = "Female", preferredLanguage = "mk", emergencyContactName = "Marko",
                emergencyContactPhone = "+38970999888",
            },
            Ct)).EnsureSuccessStatusCode();

        // The email link flow is covered in AuthTests; here the account is confirmed directly.
        await TestData.ExecuteAsync(fixture.AdminConnectionString, "UPDATE identity.users SET email_confirmed = true WHERE normalized_email = upper($1)", email);
        return email;
    }

    private async Task<Account> LoginAsync(string email, string password, string device)
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email, password, deviceName = device }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var tokens = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var access = tokens.GetProperty("accessToken").GetString()!;
        var userId = Guid.Parse(JsonDocument.Parse(Base64Url(access.Split('.')[1])).RootElement.GetProperty("sub").GetString()!);
        return new Account(userId, access, tokens.GetProperty("refreshToken").GetString()!);
    }

    private Task<HttpResponseMessage> RefreshAsync(Account account) =>
        _client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = account.RefreshToken }, Ct);

    private async Task<HttpResponseMessage> SendAsync(Account account, HttpMethod method, string url, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", account.AccessToken);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await _client.SendAsync(request, Ct);
    }

    private async Task<JsonElement> GetJsonAsync(Account account, string url)
    {
        var response = await SendAsync(account, HttpMethod.Get, url);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private const string PhotoContainer = "profile-photos";

    /// <summary>Asks for an upload link and PUTs the bytes straight to storage, like the apps will.</summary>
    private async Task<(string FileName, string UploadUrl)> UploadAsync(Account account, byte[] content)
    {
        var link = await (await SendAsync(account, HttpMethod.Post, "/api/v1/me/photo/upload-url")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var uploadUrl = link.GetProperty("uploadUrl").GetString()!;
        using var plain = new HttpClient();
        using var put = new HttpRequestMessage(HttpMethod.Put, uploadUrl) { Content = new ByteArrayContent(content) };
        put.Headers.Add("x-ms-blob-type", "BlockBlob");
        (await plain.SendAsync(put, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        return (link.GetProperty("fileName").GetString()!, uploadUrl);
    }

    /// <summary>The stored photo's file name (what the database points at).</summary>
    private async Task<string> StoredPhotoAsync(Account account)
    {
        await using var dataSource = NpgsqlDataSource.Create(fixture.AdminConnectionString);
        await using var command = dataSource.CreateCommand("SELECT profile_photo_blob FROM identity.users WHERE id = $1");
        command.Parameters.Add(new NpgsqlParameter { Value = account.UserId });
        return (string)(await command.ExecuteScalarAsync(Ct))!;
    }

    private async Task<(long GymUsers, long Roles)> CountOwnRowsAsync(Guid? userId)
    {
        await using var dataSource = NpgsqlDataSource.Create(fixture.AppConnectionString);
        await using var connection = await dataSource.OpenConnectionAsync(Ct);
        await using (var set = new NpgsqlCommand("SELECT set_config('app.current_gym_id', '', false), set_config('app.current_user_id', $1, false)", connection))
        {
            set.Parameters.Add(new NpgsqlParameter { Value = userId?.ToString() ?? string.Empty });
            await set.ExecuteNonQueryAsync(Ct);
        }

        await using var count = new NpgsqlCommand(
            "SELECT (SELECT count(*) FROM tenancy.gym_users), (SELECT count(*) FROM tenancy.gym_user_roles)", connection);
        await using var reader = await count.ExecuteReaderAsync(Ct);
        await reader.ReadAsync(Ct);
        return (reader.GetInt64(0), reader.GetInt64(1));
    }

    private async Task<object[]> QueryRowAsync(string sql, params object[] values)
    {
        await using var dataSource = NpgsqlDataSource.Create(fixture.AdminConnectionString);
        await using var command = dataSource.CreateCommand(sql);
        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = value });
        }

        await using var reader = await command.ExecuteReaderAsync(Ct);
        (await reader.ReadAsync(Ct)).ShouldBeTrue();
        var row = new object[reader.FieldCount];
        reader.GetValues(row);
        return row;
    }

    private async Task DrainOutboxAsync()
    {
        var outbox = _api.Services.GetRequiredService<OutboxProcessor>();
        while (await outbox.ProcessBatchAsync(Ct) > 0)
        {
        }
    }

    private static byte[] Base64Url(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(padded.PadRight(padded.Length + ((4 - (padded.Length % 4)) % 4), '='));
    }
}
