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
/// Containers are created on first use: private, except the public ones (<see cref="FileContainers.IsPublic"/>),
/// which allow anonymous reads of single files but no listing. In Azure the storage account must allow that
/// (Terraform, #12: allow_nested_items_to_be_public, container access type "blob").
/// </summary>
internal sealed class BlobFileStorage(IOptions<StorageOptions> options, TimeProvider clock) : IFileStorage
{
    private readonly Lazy<BlobServiceClient> _service = new(() => new BlobServiceClient(options.Value.ConnectionString));
    private readonly ConcurrentDictionary<string, Task> _ensured = new(StringComparer.Ordinal);
    private UserDelegationKey? _delegationKey;

    public async Task<SignedLink> CreateUploadLinkAsync(string container, string fileName, TimeSpan validFor, CancellationToken cancellationToken)
    {
        var blob = await BlobAsync(container, fileName, cancellationToken);

        // Create only, no Write: the link can make this blob but not replace it once it exists.
        return await SignAsync(blob, BlobSasPermissions.Create, validFor, readHeaders: false, cancellationToken);
    }

    public async Task<SignedLink> CreateReadLinkAsync(string container, string fileName, TimeSpan validFor, CancellationToken cancellationToken)
    {
        var blob = await BlobAsync(container, fileName, cancellationToken);
        return await SignAsync(blob, BlobSasPermissions.Read, validFor, readHeaders: true, cancellationToken);
    }

    public async Task<byte[]?> ReadAsync(string container, string fileName, CancellationToken cancellationToken)
    {
        var blob = await BlobAsync(container, fileName, cancellationToken);
        try
        {
            var result = await blob.DownloadContentAsync(cancellationToken);
            return result.Value.Content.ToArray();
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task WriteAsync(string container, string fileName, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        var blob = await BlobAsync(container, fileName, cancellationToken);
        await blob.UploadAsync(
            BinaryData.FromBytes(content),
            new BlobUploadOptions
            {
                HttpHeaders = new BlobHttpHeaders
                {
                    ContentType = contentType,
                    ContentDisposition = "inline",
                    // Public files never change (new upload = new name): let browsers and CDNs keep them for a year.
                    CacheControl = FileContainers.IsPublic(container) ? "public, max-age=31536000, immutable" : null,
                },
                Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All }, // never overwrite
            },
            cancellationToken);
    }

    public async Task<int> DeleteOlderThanAsync(string container, DateTimeOffset before, CancellationToken cancellationToken)
    {
        var containerClient = await ContainerAsync(container, cancellationToken);
        var deleted = 0;
        await foreach (var item in containerClient.GetBlobsAsync(cancellationToken: cancellationToken))
        {
            if (item.Properties.LastModified is { } modified && modified < before)
            {
                await containerClient.DeleteBlobIfExistsAsync(item.Name, cancellationToken: cancellationToken);
                deleted++;
            }
        }

        return deleted;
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

    public async Task DeleteAsync(string container, string fileName, CancellationToken cancellationToken)
    {
        var blob = await BlobAsync(container, fileName, cancellationToken);
        await blob.DeleteIfExistsAsync(cancellationToken: cancellationToken);
    }

    public Uri PublicUrl(string container, string fileName)
    {
        if (!FileContainers.IsPublic(container))
        {
            throw new InvalidOperationException($"Container '{container}' is private: use a signed read link.");
        }

        return Public(_service.Value.GetBlobContainerClient(container).GetBlobClient(fileName).Uri);
    }

    private async Task<BlobClient> BlobAsync(string container, string fileName, CancellationToken cancellationToken) =>
        (await ContainerAsync(container, cancellationToken)).GetBlobClient(fileName);

    private async Task<BlobContainerClient> ContainerAsync(string container, CancellationToken cancellationToken)
    {
        var containerClient = _service.Value.GetBlobContainerClient(container);
        var access = FileContainers.IsPublic(container) ? PublicAccessType.Blob : PublicAccessType.None;
        // Shared by every caller, so it must not carry one caller's cancellation, and a failure (a storage blip) must not
        // stay cached: the next call tries again (review item 8).
        var ensured = _ensured.GetOrAdd(container, _ => containerClient.CreateIfNotExistsAsync(access, cancellationToken: CancellationToken.None));
        try
        {
            await ensured.WaitAsync(cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            _ensured.TryRemove(new KeyValuePair<string, Task>(container, ensured));
            throw;
        }

        return containerClient;
    }

    private async Task<SignedLink> SignAsync(
        BlobClient blob, BlobSasPermissions permissions, TimeSpan validFor, bool readHeaders, CancellationToken cancellationToken)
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
        if (readHeaders)
        {
            // Signed into the link, so storage answers with these headers whatever was stored: a file is shown with
            // the type its (server-chosen) name implies, and anything unknown is downloaded, never rendered.
            var contentType = FileSignatures.ContentTypeOf(blob.Name);
            sas.ContentType = contentType ?? "application/octet-stream";
            sas.ContentDisposition = contentType is null ? "attachment" : "inline";
        }

        Uri url;
        if (blob.CanGenerateSasUri)
        {
            url = blob.GenerateSasUri(sas); // signed with the account key (Azurite)
        }
        else
        {
            // Managed identity: Azure gives a short-lived user delegation key to sign with.
            var key = await DelegationKeyAsync(now, expires, cancellationToken);
            url = new BlobUriBuilder(blob.Uri) { Sas = sas.ToSasQueryParameters(key, _service.Value.AccountName) }.ToUri();
        }

        return new SignedLink(Public(url), expires);
    }

    /// <summary>
    /// One user delegation key for a few hours instead of a network call per signed link (review item 8). A link can't
    /// outlive the key that signed it, so a key is reused only while it covers the new link's whole lifetime.
    /// </summary>
    private async Task<UserDelegationKey> DelegationKeyAsync(DateTimeOffset now, DateTimeOffset linkExpires, CancellationToken cancellationToken)
    {
        if (_delegationKey is { } cached && cached.SignedExpiresOn >= linkExpires && cached.SignedStartsOn <= now.AddMinutes(-2))
        {
            return cached;
        }

        var key = (await _service.Value.GetUserDelegationKeyAsync(now.AddMinutes(-5), now.AddHours(6), cancellationToken)).Value;
        _delegationKey = key;
        return key;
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
