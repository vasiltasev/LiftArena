using System.Collections.Concurrent;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using LiftArena.Host.Platform;
using LiftArena.SharedKernel.Storage;
using Microsoft.Extensions.Options;

namespace LiftArena.Host.Storage;

/// <summary>"Storage" settings.</summary>
public sealed class StorageOptions
{
    public const string Section = "Storage";

    /// <summary>
    /// Locally Azurite's connection string (account key), which can sign links itself. In Azure (#12) the API uses its
    /// managed identity instead and signs with a user delegation key, so no storage key exists anywhere in the app.
    /// </summary>
    public string ConnectionString { get; set; } = "UseDevelopmentStorage=true";

    /// <summary>
    /// Base URL clients use to reach storage, when it differs from the API's (in Docker Compose the API talks to
    /// "azurite:10000", the browser to "localhost:10000"). Links are rewritten to it.
    /// </summary>
    public Uri? PublicEndpoint { get; set; }

    /// <summary>
    /// Web app origins allowed to upload straight to storage (e.g. http://localhost:5173). Set locally only; in Azure
    /// Terraform owns the storage account's CORS rules. See <see cref="StorageCorsSetup"/>.
    /// </summary>
#pragma warning disable CA1819 // options class bound from configuration: an array is the natural shape
    public string[] CorsAllowedOrigins { get; set; } = [];
#pragma warning restore CA1819
}

/// <summary>
/// <see cref="IFileStorage"/> on Azure Blob Storage (Azurite locally). Signed links are SAS URLs: limited to one blob,
/// minimal permissions (create/write for uploads, read for downloads), a few minutes long, HTTPS-only in Azure.
/// Containers are private and created on first use.
/// </summary>
internal sealed class BlobFileStorage(IOptions<StorageOptions> options, TimeProvider clock) : IFileStorage
{
    private readonly Lazy<BlobServiceClient> _service = new(() => new BlobServiceClient(options.Value.ConnectionString));
    private readonly ConcurrentDictionary<string, Task> _ensured = new(StringComparer.Ordinal);

    public async Task<SignedLink> CreateUploadLinkAsync(string container, string fileName, TimeSpan validFor, CancellationToken cancellationToken)
    {
        var blob = await BlobAsync(container, fileName, cancellationToken);
        return await SignAsync(blob, BlobSasPermissions.Create | BlobSasPermissions.Write, validFor, cancellationToken);
    }

    public async Task<SignedLink> CreateReadLinkAsync(string container, string fileName, TimeSpan validFor, CancellationToken cancellationToken)
    {
        var blob = await BlobAsync(container, fileName, cancellationToken);
        return await SignAsync(blob, BlobSasPermissions.Read, validFor, cancellationToken);
    }

    public async Task<StoredFile?> GetAsync(string container, string fileName, CancellationToken cancellationToken)
    {
        var blob = await BlobAsync(container, fileName, cancellationToken);
        try
        {
            BlobProperties properties = await blob.GetPropertiesAsync(cancellationToken: cancellationToken);
            return new StoredFile(properties.ContentLength, properties.ContentType);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task<byte[]> ReadStartAsync(string container, string fileName, int length, CancellationToken cancellationToken)
    {
        var blob = await BlobAsync(container, fileName, cancellationToken);
        var result = await blob.DownloadContentAsync(
            new BlobDownloadOptions { Range = new HttpRange(0, length) }, cancellationToken);
        return result.Value.Content.ToArray();
    }

    public async Task DeleteAsync(string container, string fileName, CancellationToken cancellationToken)
    {
        var blob = await BlobAsync(container, fileName, cancellationToken);
        await blob.DeleteIfExistsAsync(cancellationToken: cancellationToken);
    }

    private async Task<BlobClient> BlobAsync(string container, string fileName, CancellationToken cancellationToken)
    {
        var containerClient = _service.Value.GetBlobContainerClient(container);
        await _ensured.GetOrAdd(container, _ => containerClient.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken));
        return containerClient.GetBlobClient(fileName);
    }

    private async Task<SignedLink> SignAsync(BlobClient blob, BlobSasPermissions permissions, TimeSpan validFor, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var expires = now + validFor;
        var sas = new BlobSasBuilder(permissions, expires)
        {
            BlobContainerName = blob.BlobContainerName,
            BlobName = blob.Name,
            Resource = "b",
            StartsOn = now.AddMinutes(-2), // tolerate small clock differences between machines
        };

        Uri url;
        if (blob.CanGenerateSasUri)
        {
            url = blob.GenerateSasUri(sas); // signed with the account key (Azurite)
        }
        else
        {
            // Managed identity: Azure gives a short-lived user delegation key to sign with.
            var key = await _service.Value.GetUserDelegationKeyAsync(now.AddMinutes(-2), expires, cancellationToken);
            url = new BlobUriBuilder(blob.Uri) { Sas = sas.ToSasQueryParameters(key.Value, _service.Value.AccountName) }.ToUri();
        }

        return new SignedLink(Public(url), expires);
    }

    private Uri Public(Uri url)
    {
        if (options.Value.PublicEndpoint is not { } endpoint)
        {
            return url;
        }

        return new UriBuilder(url) { Scheme = endpoint.Scheme, Host = endpoint.Host, Port = endpoint.Port }.Uri;
    }
}

public static class StorageRegistration
{
    public static IServiceCollection AddFileStorage(this IServiceCollection services, HostMode mode)
    {
        services.AddOptions<StorageOptions>().BindConfiguration(StorageOptions.Section);
        services.AddSingleton<IFileStorage, BlobFileStorage>();
        if (mode == HostMode.Api && !HostModes.IsGeneratingOpenApiDocument)
        {
            services.AddHostedService<StorageCorsSetup>();
        }

        return services;
    }
}
