using System.Net;
using Azure.Storage.Blobs;

namespace LiftArena.IntegrationTests;

/// <summary>
/// #21: the web app uploads photos straight to storage from the browser, which needs a CORS rule on storage. Locally
/// the API sets it on Azurite at startup (Storage:CorsAllowedOrigins, http://localhost:5173 in Development).
/// </summary>
public sealed class StorageCorsTests(DatabaseFixture fixture)
{
    private const string WebOrigin = "http://localhost:5173";

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Api_lets_the_web_app_upload_to_local_storage()
    {
        using var api = fixture.Api.CreateClient(); // starts the API host and its startup services
        var service = new BlobServiceClient(fixture.StorageConnectionString);

        // Set by a background service right after startup: wait briefly for it.
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            var properties = (await service.GetPropertiesAsync(Ct)).Value;
            if (properties.Cors.Any(rule => rule.AllowedOrigins.Contains(WebOrigin, StringComparison.Ordinal)))
            {
                break;
            }

            DateTime.UtcNow.ShouldBeLessThan(deadline, "the API should have set the CORS rule");
            await Task.Delay(200, Ct);
        }

        // What the browser does before the PUT: a preflight asking whether this origin may PUT with these headers.
        using var http = new HttpClient();
        using var preflight = new HttpRequestMessage(HttpMethod.Options, service.GetBlobContainerClient("profile-photos").GetBlobClient("someone/photo").Uri);
        preflight.Headers.Add("Origin", WebOrigin);
        preflight.Headers.Add("Access-Control-Request-Method", "PUT");
        preflight.Headers.Add("Access-Control-Request-Headers", "content-type,x-ms-blob-type");

        using var response = await http.SendAsync(preflight, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.GetValues("Access-Control-Allow-Origin").ShouldContain(WebOrigin);
    }

    [Fact]
    public async Task Other_websites_may_not_upload()
    {
        using var api = fixture.Api.CreateClient();
        var service = new BlobServiceClient(fixture.StorageConnectionString);
        using var http = new HttpClient();
        using var preflight = new HttpRequestMessage(HttpMethod.Options, service.GetBlobContainerClient("profile-photos").GetBlobClient("someone/photo").Uri);
        preflight.Headers.Add("Origin", "https://evil.example");
        preflight.Headers.Add("Access-Control-Request-Method", "PUT");

        using var response = await http.SendAsync(preflight, Ct);

        response.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
    }
}
