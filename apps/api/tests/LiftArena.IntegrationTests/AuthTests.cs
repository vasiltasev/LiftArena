using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using LiftArena.Notifications.Email.Sending;
using LiftArena.SharedKernel.Messaging;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>
/// Every account flow of #19 over HTTP, with real JWTs, the real outbox and a capturing email provider: register →
/// email → confirm → login → refresh → logout, token reuse, parallel refresh, lockout, password reset, sessions,
/// enumeration safety, rate limits.
/// </summary>
[Collection(OutboxCollection.Name)]
public sealed partial class AuthTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private const string Password = "correct horse battery";
    private readonly CapturingSender _emails = new();
    private WebApplicationFactory<Program> _api = null!;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _api = fixture.Api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(_emails);
            services.AddTransient<IEmailSender>(sp => sp.GetRequiredService<CapturingSender>());
        }));
        _ = _api.Services;
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Register_confirm_by_email_link_then_log_in()
    {
        var email = NewEmail();
        using var client = _api.CreateClient();

        var register = await client.PostAsJsonAsync("/api/v1/auth/register", Registration(email), Ct);
        register.StatusCode.ShouldBe(HttpStatusCode.Created);

        (await LoginAsync(client, email)).ShouldBeProblem(HttpStatusCode.Forbidden, "identity.email_not_confirmed");

        var link = await EmailLinkAsync(email, "confirm-email");
        (await client.PostAsJsonAsync("/api/v1/auth/confirm-email", new { link.UserId, link.Token }, Ct)).StatusCode
            .ShouldBe(HttpStatusCode.NoContent);

        var tokens = await TokensAsync(await LoginAsync(client, email));
        tokens.AccessToken.ShouldNotBeNullOrEmpty();
        tokens.RefreshToken.Length.ShouldBeGreaterThan(40);
    }

    [Fact]
    public async Task The_confirmation_email_is_in_the_users_language_and_the_link_works_once_confirmed()
    {
        var email = NewEmail();
        using var client = _api.CreateClient();
        await client.PostAsJsonAsync("/api/v1/auth/register", Registration(email) with { PreferredLanguage = "en" }, Ct);

        await DrainOutboxAsync();
        _emails.Sent.Single(e => e.To == email).Subject.ShouldBe("Confirm your email address");

        var link = await EmailLinkAsync(email, "confirm-email");
        await client.PostAsJsonAsync("/api/v1/auth/confirm-email", new { link.UserId, link.Token }, Ct);
        (await client.PostAsJsonAsync("/api/v1/auth/confirm-email", new { link.UserId, link.Token }, Ct)).StatusCode
            .ShouldBe(HttpStatusCode.NoContent, "clicking the link twice is fine");
        (await client.PostAsJsonAsync("/api/v1/auth/confirm-email", new { link.UserId, Token = "bm90LWEtdG9rZW4" }, Ct)).StatusCode
            .ShouldBe(HttpStatusCode.NoContent, "already confirmed");
    }

    [Fact]
    public async Task Refresh_rotates_and_reusing_an_old_refresh_token_ends_the_session()
    {
        using var client = _api.CreateClient();
        var first = await ConfirmedLoginAsync(client);

        var second = await TokensAsync(await RefreshAsync(client, first.RefreshToken));
        second.RefreshToken.ShouldNotBe(first.RefreshToken);

        // The old token again: someone else has a copy. The session ends for everyone holding its tokens.
        (await RefreshAsync(client, first.RefreshToken)).ShouldBeProblem(HttpStatusCode.Unauthorized, "identity.refresh_token_invalid");
        (await RefreshAsync(client, second.RefreshToken)).ShouldBeProblem(HttpStatusCode.Unauthorized, "identity.refresh_token_invalid");
    }

    [Fact]
    public async Task Two_refreshes_with_the_same_token_at_once_cannot_both_succeed()
    {
        using var client = _api.CreateClient();
        var tokens = await ConfirmedLoginAsync(client);

        var results = await Task.WhenAll(RefreshAsync(client, tokens.RefreshToken), RefreshAsync(client, tokens.RefreshToken));

        results.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        results.Count(r => r.StatusCode == HttpStatusCode.Unauthorized).ShouldBe(1);
    }

    [Fact]
    public async Task Sessions_are_listed_and_can_be_logged_out_one_by_one_or_all()
    {
        var email = NewEmail();
        using var client = _api.CreateClient();
        await RegisterAndConfirmAsync(client, email);
        var phone = await TokensAsync(await LoginAsync(client, email, "Ana's iPhone"));
        var laptop = await TokensAsync(await LoginAsync(client, email, "Laptop"));

        var sessions = await SessionsAsync(client, laptop.AccessToken);
        sessions.Select(s => s.DeviceName).ShouldBe(["Laptop", "Ana's iPhone"], ignoreOrder: true);
        sessions.Single(s => s.Current).DeviceName.ShouldBe("Laptop");

        var phoneSession = sessions.Single(s => s.DeviceName == "Ana's iPhone").Id;
        using (var revoke = Authorized(HttpMethod.Delete, $"/api/v1/me/sessions/{phoneSession}", laptop.AccessToken))
        {
            (await client.SendAsync(revoke, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await RefreshAsync(client, phone.RefreshToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await SessionsAsync(client, laptop.AccessToken)).ShouldHaveSingleItem();

        using (var all = Authorized(HttpMethod.Post, "/api/v1/auth/logout-all", laptop.AccessToken))
        {
            (await client.SendAsync(all, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await RefreshAsync(client, laptop.RefreshToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_ends_this_device_and_someone_elses_session_looks_missing()
    {
        using var client = _api.CreateClient();
        var mine = await ConfirmedLoginAsync(client);
        var other = await ConfirmedLoginAsync(client);
        var otherSession = (await SessionsAsync(client, other.AccessToken)).Single().Id;

        using (var steal = Authorized(HttpMethod.Delete, $"/api/v1/me/sessions/{otherSession}", mine.AccessToken))
        {
            (await client.SendAsync(steal, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "identity.session_not_found");
        }

        (await client.PostAsJsonAsync("/api/v1/auth/logout", new { mine.RefreshToken }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await RefreshAsync(client, mine.RefreshToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await RefreshAsync(client, other.RefreshToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Wrong_passwords_lock_the_account_and_unknown_emails_look_the_same()
    {
        var email = NewEmail();
        using var client = _api.CreateClient();
        await RegisterAndConfirmAsync(client, email);

        (await client.PostAsJsonAsync("/api/v1/auth/login", new { Email = NewEmail(), Password }, Ct))
            .ShouldBeProblem(HttpStatusCode.Unauthorized, "identity.invalid_credentials");

        for (var attempt = 0; attempt < 5; attempt++)
        {
            (await client.PostAsJsonAsync("/api/v1/auth/login", new { Email = email, Password = "wrong password!" }, Ct))
                .ShouldBeProblem(HttpStatusCode.Unauthorized, "identity.invalid_credentials");
        }

        (await LoginAsync(client, email)).ShouldBeProblem(HttpStatusCode.Forbidden, "identity.locked_out");
    }

    [Fact]
    public async Task Password_reset_by_email_link_changes_the_password_and_logs_out_every_device()
    {
        var email = NewEmail();
        using var client = _api.CreateClient();
        await RegisterAndConfirmAsync(client, email);
        var before = await TokensAsync(await LoginAsync(client, email));

        (await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { Email = email }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var link = await EmailLinkAsync(email, "reset-password");

        const string newPassword = "a brand new passphrase";
        (await client.PostAsJsonAsync("/api/v1/auth/reset-password", new { link.UserId, link.Token, NewPassword = newPassword }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await RefreshAsync(client, before.RefreshToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await LoginAsync(client, email)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync("/api/v1/auth/login", new { Email = email, Password = newPassword }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // The link is single-use: the security stamp changed with the password.
        (await client.PostAsJsonAsync("/api/v1/auth/reset-password", new { link.UserId, link.Token, NewPassword = "yet another passphrase" }, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "identity.link_invalid");
    }

    [Fact]
    public async Task Forgot_password_and_resend_do_not_reveal_whether_an_account_exists()
    {
        using var client = _api.CreateClient();
        var nobody = NewEmail();

        (await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { Email = nobody }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await client.PostAsJsonAsync("/api/v1/auth/resend-confirmation", new { Email = nobody }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Accepted);

        await DrainOutboxAsync();
        _emails.Sent.ShouldNotContain(e => e.To == nobody);
    }

    [Fact]
    public async Task Registration_checks_its_fields_and_refuses_a_taken_email()
    {
        var email = NewEmail();
        using var client = _api.CreateClient();
        await client.PostAsJsonAsync("/api/v1/auth/register", Registration(email), Ct);

        (await client.PostAsJsonAsync("/api/v1/auth/register", Registration(email.ToUpperInvariant()), Ct))
            .ShouldBeProblem(HttpStatusCode.Conflict, "identity.email_taken");

        var invalid = await client.PostAsJsonAsync(
            "/api/v1/auth/register",
            Registration(NewEmail()) with { Password = "short", PhoneNumber = "070123456", PreferredLanguage = "de", Gender = "Robot" },
            Ct);
        invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var errors = (await invalid.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        errors.GetProperty("password")[0].GetString().ShouldBe("identity.password_too_short");
        errors.GetProperty("phoneNumber")[0].GetString().ShouldBe("common.phone_invalid");
        errors.GetProperty("preferredLanguage")[0].GetString().ShouldBe("identity.language_invalid");
        errors.GetProperty("gender")[0].GetString().ShouldBe("identity.gender_invalid");
    }

    [Fact]
    public async Task A_platform_admin_opens_the_jobs_dashboard_with_a_real_token()
    {
        using var client = _api.CreateClient();
        var admin = await TokensAsync(await client.PostAsJsonAsync(
            "/api/v1/auth/login", new { Email = "admin@liftarena.local", Password = "LiftArena-demo-1" }, Ct));

        using var request = Authorized(HttpMethod.Get, "/admin/jobs", admin.AccessToken);
        (await client.SendAsync(request, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Login_is_rate_limited_per_client()
    {
        await using var limited = fixture.Api.WithWebHostBuilder(b => b.UseSetting("RateLimits:auth-login:PermitLimit", "2"));
        using var client = limited.CreateClient();

        for (var i = 0; i < 2; i++)
        {
            (await client.PostAsJsonAsync("/api/v1/auth/login", new { Email = NewEmail(), Password }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        var blocked = await client.PostAsJsonAsync("/api/v1/auth/login", new { Email = NewEmail(), Password }, Ct);
        blocked.ShouldBeProblem(HttpStatusCode.TooManyRequests, "common.too_many_requests");
        blocked.Headers.Contains("Retry-After").ShouldBeTrue();
    }

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private static RegistrationBody Registration(string email) =>
        new(email, Password, "Ana", "Petrovska", "+38970123456", "1995-04-12", "Female", "mk", "Marko", "+38970999888");

    private async Task<TokenBody> ConfirmedLoginAsync(HttpClient client)
    {
        var email = NewEmail();
        await RegisterAndConfirmAsync(client, email);
        return await TokensAsync(await LoginAsync(client, email));
    }

    private async Task RegisterAndConfirmAsync(HttpClient client, string email)
    {
        (await client.PostAsJsonAsync("/api/v1/auth/register", Registration(email), Ct)).EnsureSuccessStatusCode();
        var link = await EmailLinkAsync(email, "confirm-email");
        (await client.PostAsJsonAsync("/api/v1/auth/confirm-email", new { link.UserId, link.Token }, Ct)).EnsureSuccessStatusCode();
    }

    private Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string? device = null) =>
        client.PostAsJsonAsync("/api/v1/auth/login", new { Email = email, Password, DeviceName = device }, Ct);

    private Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshToken) =>
        client.PostAsJsonAsync("/api/v1/auth/refresh", new { RefreshToken = refreshToken }, Ct);

    private async Task<List<SessionBody>> SessionsAsync(HttpClient client, string accessToken)
    {
        using var request = Authorized(HttpMethod.Get, "/api/v1/me/sessions", accessToken);
        var response = await client.SendAsync(request, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<List<SessionBody>>(Ct))!;
    }

    private static HttpRequestMessage Authorized(HttpMethod method, string url, string accessToken) =>
        new(method, url) { Headers = { Authorization = new AuthenticationHeaderValue("Bearer", accessToken) } };

    private async Task<TokenBody> TokensAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<TokenBody>(Ct))!;
    }

    /// <summary>Delivers queued events (the confirmation / reset emails) and reads the link from the newest matching email.</summary>
    private async Task<(Guid UserId, string Token)> EmailLinkAsync(string email, string page)
    {
        await DrainOutboxAsync();
        var sent = _emails.Sent.Where(e => e.To == email && e.Text.Contains($"/{page}?", StringComparison.Ordinal)).ToList();
        sent.ShouldNotBeEmpty($"no {page} email for {email}");
        var match = Link().Match(sent[^1].Text);
        match.Success.ShouldBeTrue();
        return (Guid.Parse(match.Groups["user"].Value), match.Groups["token"].Value);
    }

    private async Task DrainOutboxAsync()
    {
        var outbox = _api.Services.GetRequiredService<OutboxProcessor>();
        while (await outbox.ProcessBatchAsync(Ct) > 0)
        {
        }
    }

    [GeneratedRegex(@"userId=(?<user>[0-9a-f-]{36})&token=(?<token>[A-Za-z0-9_-]+)")]
    private static partial Regex Link();

    private sealed record RegistrationBody(
        string Email, string Password, string FirstName, string LastName, string PhoneNumber, string DateOfBirth,
        string Gender, string PreferredLanguage, string? EmergencyContactName, string? EmergencyContactPhone);

    private sealed record TokenBody(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt);

    private sealed record SessionBody(Guid Id, string DeviceName, DateTimeOffset CreatedAt, DateTimeOffset LastUsedAt, bool Current);
}

internal static class ProblemAssertions
{
    public static void ShouldBeProblem(this HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        response.StatusCode.ShouldBe(status, body);
        JsonDocument.Parse(body).RootElement.GetProperty("code").GetString().ShouldBe(code);
    }
}
