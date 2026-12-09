using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.SharedKernel.Storage;
using LiftArena.Tenancy.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#23: logo and hero image in the public branding container (real Azurite), checked like profile photos.</summary>
public class BrandingImageTests(DatabaseFixture fixture)
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x02, 0x03];

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_owner_sets_a_logo_that_anyone_can_load_by_its_permanent_address()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        var client = fixture.Api.ClientFor(owner.UserId);

        var fileName = await UploadAsync(client, gym, Png);
        var set = await client.PutAsJsonAsync($"/api/v1/gyms/{gym}/branding/logo", new { fileName }, Ct);

        set.StatusCode.ShouldBe(HttpStatusCode.OK, await set.Content.ReadAsStringAsync(Ct));
        var branding = await set.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var logoUrl = branding.GetProperty("logoUrl").GetString()!;
        logoUrl.ShouldNotContain("sig=", Case.Insensitive, "public address, not a signed link that expires");
        branding.GetProperty("version").GetUInt32().ShouldNotBe(0u, "a new version, so phones re-download the theme");

        using var anonymous = new HttpClient();
        using var logo = await anonymous.GetAsync(logoUrl, Ct);
        logo.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await logo.Content.ReadAsByteArrayAsync(Ct)).ShouldBe(Png);
        logo.Content.Headers.ContentType!.MediaType.ShouldBe("image/png");
        logo.Headers.CacheControl!.ToString().ShouldContain("immutable");

        var publicGym = await fixture.Api.ClientFor(null).GetFromJsonAsync<JsonElement>($"/api/v1/public/gyms/test-{gym:N}", Ct);
        publicGym.GetProperty("branding").GetProperty("logoUrl").GetString().ShouldBe(logoUrl);

        // The email header uses the same public address and the gym's colour.
        var tenancy = fixture.Api.Services.CreateScope().ServiceProvider.GetRequiredService<ITenancyApi>();
        var forEmails = await tenancy.GetBrandingAsync(gym, Ct);
        forEmails!.LogoUrl!.ToString().ShouldBe(logoUrl);
        forEmails.PrimaryColor.ShouldBe("#4F46E5", "no colors saved yet: LiftArena's neutral brand");
    }

    [Fact]
    public async Task Replacing_or_removing_an_image_deletes_the_old_file()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        var client = fixture.Api.ClientFor(owner.UserId);
        using var anonymous = new HttpClient();

        var first = await SetAsync(client, gym, "hero", await UploadAsync(client, gym, Jpeg));
        var second = await SetAsync(client, gym, "hero", await UploadAsync(client, gym, Png));

        second.ShouldNotBe(first);
        (await anonymous.GetAsync(first, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await anonymous.GetAsync(second, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var removed = await client.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/branding/hero", UriKind.Relative), Ct);
        removed.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await removed.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("heroImageUrl").ValueKind.ShouldBe(JsonValueKind.Null);
        (await anonymous.GetAsync(second, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Only_real_images_within_the_size_limit_are_published()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        var client = fixture.Api.ClientFor(owner.UserId);
        var files = fixture.Api.Services.GetRequiredService<IFileStorage>();

        // An SVG (could carry scripts) or any other non-image is refused, and the upload is deleted.
        var svg = await UploadAsync(client, gym, "<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>"u8.ToArray());
        (await client.PutAsJsonAsync($"/api/v1/gyms/{gym}/branding/logo", new { fileName = svg }, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "tenancy.image_invalid");
        (await files.GetAsync(FileContainers.Uploads, svg, Ct)).ShouldBeNull();

        // 1.5 MB: too large for a logo (1 MB), fine for a hero image (3 MB).
        byte[] big = [.. Png, .. new byte[1_500_000]];
        (await client.PutAsJsonAsync($"/api/v1/gyms/{gym}/branding/logo", new { fileName = await UploadAsync(client, gym, big) }, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "tenancy.image_too_large");
        (await client.PutAsJsonAsync($"/api/v1/gyms/{gym}/branding/hero", new { fileName = await UploadAsync(client, gym, big) }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_gym_can_only_use_files_uploaded_through_its_own_links()
    {
        var gymA = await TestData.CreateGymAsync(Admin);
        var ownerA = await TestData.AddPersonAsync(Admin, gymA, roles: ["Owner"]);
        var gymB = await TestData.CreateGymAsync(Admin);
        var ownerB = await TestData.AddPersonAsync(Admin, gymB, roles: ["Owner"]);

        var fromA = await UploadAsync(fixture.Api.ClientFor(ownerA.UserId), gymA, Png);

        (await fixture.Api.ClientFor(ownerB.UserId).PutAsJsonAsync($"/api/v1/gyms/{gymB}/branding/logo", new { fileName = fromA }, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "tenancy.image_invalid");
        (await fixture.Api.ClientFor(ownerB.UserId).PutAsJsonAsync($"/api/v1/gyms/{gymB}/branding/logo", new { fileName = $"gyms/{gymB}/../../{fromA}" }, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "tenancy.image_invalid");
    }

    [Theory]
    [InlineData("Manager")]
    [InlineData("FrontDesk")]
    public async Task Only_the_owner_changes_images(string role)
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var person = await TestData.AddPersonAsync(Admin, gym, roles: [role]);
        var client = fixture.Api.ClientFor(person.UserId);

        (await client.PostAsync(new Uri($"/api/v1/gyms/{gym}/branding/upload-url", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await client.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/branding/logo", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private async Task<string> SetAsync(HttpClient client, Guid gym, string image, string fileName)
    {
        var response = await client.PutAsJsonAsync($"/api/v1/gyms/{gym}/branding/{image}", new { fileName }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty(image == "logo" ? "logoUrl" : "heroImageUrl").GetString()!;
    }

    private async Task<string> UploadAsync(HttpClient client, Guid gym, byte[] content)
    {
        var response = await client.PostAsync(new Uri($"/api/v1/gyms/{gym}/branding/upload-url", UriKind.Relative), null, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var link = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        using var plain = new HttpClient();
        using var put = new HttpRequestMessage(HttpMethod.Put, link.GetProperty("uploadUrl").GetString()) { Content = new ByteArrayContent(content) };
        put.Headers.Add("x-ms-blob-type", "BlockBlob");
        (await plain.SendAsync(put, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        return link.GetProperty("fileName").GetString()!;
    }
}
