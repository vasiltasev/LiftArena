using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using LiftArena.Host.Platform;
using Microsoft.Extensions.Options;

namespace LiftArena.Host.Storage;

/// <summary>
/// Browsers upload profile photos straight to Blob Storage with a signed link (#20). That is a cross-origin request
/// (web app on localhost:5173, storage on localhost:10000), so storage must allow the web app's origin, or the browser
/// blocks the upload before it starts. Mobile apps aren't browsers and don't need this.
///
/// Locally (Azurite) the API sets the rule itself at startup from <c>Storage:CorsAllowedOrigins</c>. In Azure the rule
/// belongs to the infrastructure code (#12, Terraform) and the setting stays empty: the API's managed identity should
/// not have the right to change the storage account's settings.
/// </summary>
internal sealed partial class StorageCorsSetup(IOptions<StorageOptions> options, ILogger<StorageCorsSetup> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var origins = options.Value.CorsAllowedOrigins;
        if (origins.Length == 0)
        {
            return;
        }

        var rule = Rule(origins);
        var service = new BlobServiceClient(options.Value.ConnectionString);

        // Storage may start after the API (Docker Compose): keep trying instead of failing startup.
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                BlobServiceProperties properties = await service.GetPropertiesAsync(stoppingToken);
                properties.Cors = [rule]; // the whole list is replaced, so the result is the same on every start
                await service.SetPropertiesAsync(properties, stoppingToken);
                LogCorsSet(string.Join(", ", origins));
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // storage not reachable yet: log, wait, try again; never crash the API.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogCorsFailed(ex);
            }

            await Task.Delay(RetryDelay, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>
    /// Only the methods the upload and the photo display need: PUT a blob, GET / HEAD it, the browser's OPTIONS
    /// preflight. Any request header is allowed: the Azure SDKs add several x-ms-* headers, and restricting headers
    /// protects nothing here (the origin list decides who may call, the SAS signature what they may do).
    /// </summary>
    internal static BlobCorsRule Rule(IEnumerable<string> origins) => new()
    {
        AllowedOrigins = string.Join(',', origins),
        AllowedMethods = "GET,HEAD,PUT,OPTIONS",
        AllowedHeaders = "*",
        ExposedHeaders = "etag,x-ms-request-id",
        MaxAgeInSeconds = 3600,
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Blob storage CORS allows {Origins}")]
    private partial void LogCorsSet(string origins);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Setting blob storage CORS failed; trying again in 30 s")]
    private partial void LogCorsFailed(Exception exception);
}
