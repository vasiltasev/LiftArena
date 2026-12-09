using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Identity.Contracts;
using LiftArena.Notifications.Email.Sending;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Storage;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Waivers.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#39: versions, signing (typed, drawn, guardians), re-signing rules, the PDF + email, and what check-in will ask.</summary>
[Collection(OutboxCollection.Name)]
public sealed class WaiverTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private readonly CapturingSender _emails = new();
    private WebApplicationFactory<Program> _api = null!;

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _api = fixture.Api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(_emails);
            services.AddTransient<IEmailSender>(sp => sp.GetRequiredService<CapturingSender>());
        }));
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => _api.DisposeAsync();

    [Fact]
    public async Task The_owner_starts_from_a_text_in_the_gyms_language_and_publishes_version_1()
    {
        var (gym, owner) = await GymAsync();
        var client = Client(owner);

        var starter = await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/waiver/draft", Ct);
        starter.GetProperty("saved").GetBoolean().ShouldBeFalse();
        starter.GetProperty("title").GetString().ShouldBe("Изјава за прифаќање ризик и правила", "test gyms default to Macedonian");

        (await client.PutAsJsonAsync($"/api/v1/gyms/{gym}/waiver/draft", new { title = "Waiver", body = "Train safely.", requiresResign = false }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var published = await client.PostAsync(new Uri($"/api/v1/gyms/{gym}/waiver/draft/publish", UriKind.Relative), null, Ct);
        (await published.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("version").GetInt32().ShouldBe(1);

        (await client.PostAsync(new Uri($"/api/v1/gyms/{gym}/waiver/draft/publish", UriKind.Relative), null, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "waivers.no_draft");
    }

    [Fact]
    public async Task A_member_signs_and_gets_the_pdf_by_email_and_the_desk_can_open_it()
    {
        var (gym, owner) = await GymAsync();
        var templateId = await PublishAsync(gym, owner, useStarter: true); // Cyrillic text: the PDF font must cover it
        var member = await MemberAsync(gym, new DateOnly(1995, 4, 12));
        var desk = await TestData.AddPersonAsync(Admin, gym, roles: ["FrontDesk"]);

        (await InGymAsync(gym, api => api.HasSignedAsync(gym, member.GymUserId, Ct))).ShouldBeFalse();
        var signed = await Client(member.UserId).PostAsJsonAsync($"/api/v1/gyms/{gym}/waiver/sign", new { templateId, signedName = "Ana Petrovska" }, Ct);
        signed.StatusCode.ShouldBe(HttpStatusCode.Created, await signed.Content.ReadAsStringAsync(Ct));
        (await InGymAsync(gym, api => api.HasSignedAsync(gym, member.GymUserId, Ct))).ShouldBeTrue();
        (await Client(member.UserId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/me/waiver", Ct)).GetProperty("needsSignature").GetBoolean().ShouldBeFalse();

        await DrainOutboxAsync();
        var email = _emails.Sent.Single(e => e.To == member.Email);
        var attachment = email.Attachments.Single();
        attachment.ContentType.ShouldBe("application/pdf");
        System.Text.Encoding.ASCII.GetString(attachment.Content, 0, 5).ShouldBe("%PDF-");

        var status = await Client(desk.UserId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/members/{member.GymUserId}/waiver", Ct);
        var pdfUrl = status.GetProperty("signed").GetProperty("pdfUrl").GetString()!;
        using var plain = new HttpClient();
        (await plain.GetByteArrayAsync(pdfUrl, Ct)).ShouldBe(attachment.Content, "the stored copy is the emailed copy");

        (await Client(member.UserId).PostAsJsonAsync($"/api/v1/gyms/{gym}/waiver/sign", new { templateId, signedName = "Ana" }, Ct))
            .ShouldBeProblem(HttpStatusCode.Conflict, "waivers.already_signed");
    }

    [Fact]
    public async Task A_drawn_signature_is_stored_as_svg_built_by_the_server_and_markup_is_refused()
    {
        var (gym, owner) = await GymAsync();
        var templateId = await PublishAsync(gym, owner);
        var member = await MemberAsync(gym, new DateOnly(1995, 4, 12));

        var injected = await Client(member.UserId).PostAsJsonAsync($"/api/v1/gyms/{gym}/waiver/sign",
            new { templateId, signedName = "Ana", signature = new { width = 300, height = 100, strokes = new[] { "M 10 10 L 20 20\"/><script>alert(1)</script>" } } }, Ct);
        injected.ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        (await injected.Content.ReadAsStringAsync(Ct)).ShouldContain("waivers.signature_invalid");

        var drawn = await Client(member.UserId).PostAsJsonAsync($"/api/v1/gyms/{gym}/waiver/sign",
            new { templateId, signedName = "Ana", signature = new { width = 300, height = 100, strokes = new[] { "M 10 50 Q 40 10 80 50 L 120 60", "M 150 40 L 200 45" } } }, Ct);
        drawn.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = (await drawn.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var svg = await _api.Services.GetRequiredService<IFileStorage>().ReadAsync("signatures", $"{gym}/{id}-member.svg", Ct);
        System.Text.Encoding.UTF8.GetString(svg!).ShouldStartWith("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 300 100\"");

        await DrainOutboxAsync(); // the PDF embeds the drawn signature without errors
        _emails.Sent.Single(e => e.To == member.Email).Attachments.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task People_under_18_need_a_guardian_and_with_a_drawn_signature_the_guardians_too()
    {
        var (gym, owner) = await GymAsync();
        var templateId = await PublishAsync(gym, owner);
        var teen = await MemberAsync(gym, DateOnly.FromDateTime(DateTime.UtcNow.AddYears(-15)));
        var client = Client(teen.UserId);
        var drawing = new { width = 300, height = 100, strokes = new[] { "M 10 10 L 90 40" } };

        (await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/me/waiver", Ct)).GetProperty("isMinor").GetBoolean().ShouldBeTrue();
        (await (await client.PostAsJsonAsync($"/api/v1/gyms/{gym}/waiver/sign", new { templateId, signedName = "Teen" }, Ct)).Content.ReadAsStringAsync(Ct))
            .ShouldContain("waivers.guardian_required");
        (await (await client.PostAsJsonAsync($"/api/v1/gyms/{gym}/waiver/sign", new { templateId, signedName = "Teen", signature = drawing, guardianName = "Parent" }, Ct)).Content.ReadAsStringAsync(Ct))
            .ShouldContain("waivers.guardian_signature_required");

        (await client.PostAsJsonAsync($"/api/v1/gyms/{gym}/waiver/sign", new { templateId, signedName = "Teen", signature = drawing, guardianName = "Parent", guardianSignature = drawing }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_new_version_needs_a_new_signature_only_when_the_gym_asks_for_it()
    {
        var (gym, owner) = await GymAsync();
        var v1 = await PublishAsync(gym, owner);
        var member = await MemberAsync(gym, new DateOnly(1995, 4, 12));
        await Client(member.UserId).PostAsJsonAsync($"/api/v1/gyms/{gym}/waiver/sign", new { templateId = v1, signedName = "Ana" }, Ct);

        var v2 = await PublishAsync(gym, owner, requiresResign: false); // typo fixed: no need to sign again
        (await InGymAsync(gym, api => api.HasSignedAsync(gym, member.GymUserId, Ct))).ShouldBeTrue();

        await PublishAsync(gym, owner, requiresResign: true); // real change: everyone signs again
        (await InGymAsync(gym, api => api.HasSignedAsync(gym, member.GymUserId, Ct))).ShouldBeFalse();
        (await Client(member.UserId).PostAsJsonAsync($"/api/v1/gyms/{gym}/waiver/sign", new { templateId = v2, signedName = "Ana" }, Ct))
            .ShouldBeProblem(HttpStatusCode.Conflict, "waivers.waiver_changed");
    }

    [Fact]
    public async Task A_gym_without_a_waiver_lets_people_in_and_has_nothing_to_sign()
    {
        var (gym, _) = await GymAsync();
        var member = await MemberAsync(gym, new DateOnly(1995, 4, 12));

        (await InGymAsync(gym, api => api.HasSignedAsync(gym, member.GymUserId, Ct))).ShouldBeTrue();
        (await Client(member.UserId).GetAsync(new Uri($"/api/v1/gyms/{gym}/waiver", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "waivers.no_waiver");
    }

    [Theory]
    [InlineData("Manager")]
    [InlineData("Member")]
    public async Task Only_the_owner_writes_the_waiver(string role)
    {
        var (gym, _) = await GymAsync();
        var person = await TestData.AddPersonAsync(Admin, gym, roles: [role]);

        (await Client(person.UserId).GetAsync(new Uri($"/api/v1/gyms/{gym}/waiver/draft", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private async Task<(Guid Gym, Guid Owner)> GymAsync()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        return (gym, owner.UserId);
    }

    private async Task<Guid> PublishAsync(Guid gym, Guid owner, bool requiresResign = false, bool useStarter = false)
    {
        var client = Client(owner);
        var draft = await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/waiver/draft", Ct);
        var body = useStarter ? draft.GetProperty("body").GetString() : $"Version text {Guid.NewGuid():N}";
        await client.PutAsJsonAsync($"/api/v1/gyms/{gym}/waiver/draft", new { title = draft.GetProperty("title").GetString(), body, requiresResign }, Ct);
        var published = await client.PostAsync(new Uri($"/api/v1/gyms/{gym}/waiver/draft/publish", UriKind.Relative), null, Ct);
        return (await published.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<(Guid GymUserId, Guid UserId, string Email)> MemberAsync(Guid gym, DateOnly dateOfBirth)
    {
        var email = $"w-{Guid.NewGuid():N}@example.com";
        var identity = _api.Services.CreateScope().ServiceProvider.GetRequiredService<IIdentityApi>();
        var userId = (await identity.CreateConfirmedAccountAsync(new NewAccount(email, "correct horse battery", "Ana", "Petrovska", "+38970123456", dateOfBirth, "Female", "mk", "Marko", "+38970999888"), Ct))!.Value;
        return (await TestData.AddUserToGymAsync(Admin, gym, userId, "Active", null, "Member"), userId, email);
    }

    private HttpClient Client(Guid userId)
    {
        var client = _api.CreateClient();
        client.DefaultRequestHeaders.Add(TestLogin.Header, userId.ToString());
        return client;
    }

    private async Task<T> InGymAsync<T>(Guid gym, Func<IWaiversApi, Task<T>> action)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym);
        return await action(scope.ServiceProvider.GetRequiredService<IWaiversApi>());
    }

    private async Task DrainOutboxAsync()
    {
        var outbox = _api.Services.GetRequiredService<OutboxProcessor>();
        while (await outbox.ProcessBatchAsync(Ct) > 0)
        {
        }
    }
}
