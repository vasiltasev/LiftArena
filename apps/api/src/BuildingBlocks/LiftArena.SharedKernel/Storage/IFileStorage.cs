namespace LiftArena.SharedKernel.Storage;

/// <summary>
/// Files (profile photos, logos, signatures, waiver PDFs). Clients upload and download directly with short-lived signed
/// links, so file bytes never pass through the API (docs/architecture.md, "Uploads skip the API"). The Azure Blob
/// implementation lives in the host; modules only see this port.
/// </summary>
public interface IFileStorage
{
    /// <summary>A link that can write exactly this file, once, until it expires. It can't limit size or type: check after upload.</summary>
    Task<SignedLink> CreateUploadLinkAsync(string container, string fileName, TimeSpan validFor, CancellationToken cancellationToken);

    /// <summary>A read-only link to a private file, valid for a short time.</summary>
    Task<SignedLink> CreateReadLinkAsync(string container, string fileName, TimeSpan validFor, CancellationToken cancellationToken);

    /// <summary>Size and declared type of an uploaded file, or null if it doesn't exist.</summary>
    Task<StoredFile?> GetAsync(string container, string fileName, CancellationToken cancellationToken);

    /// <summary>The first bytes of a file, to check what it really is (a client can claim any content type).</summary>
    Task<byte[]> ReadStartAsync(string container, string fileName, int length, CancellationToken cancellationToken);

    Task DeleteAsync(string container, string fileName, CancellationToken cancellationToken);
}

public sealed record SignedLink(Uri Url, DateTimeOffset ExpiresAt);

public sealed record StoredFile(long Size, string? ContentType);

/// <summary>Checks a file's real type from its first bytes ("magic numbers"), not from what the uploader claimed.</summary>
public static class FileSignatures
{
    public const int BytesNeeded = 12;

    public static string? ImageType(ReadOnlySpan<byte> start) => start switch
    {
        [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, ..] => "image/png",
        [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => "image/webp", // "RIFF" .... "WEBP"
        _ => null,
    };
}
