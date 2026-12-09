namespace LiftArena.SharedKernel.Storage;

/// <summary>
/// Files (profile photos, logos, signatures, waiver PDFs). Clients upload and download directly with short-lived signed
/// links, so file bytes never pass through the API (docs/architecture.md, "Uploads skip the API"). The Azure Blob
/// implementation lives in the host; modules only see this port.
/// </summary>
/// <remarks>
/// Uploads always go to the <see cref="FileContainers.Uploads"/> staging container first. A signed link can't limit
/// size or type, so the owning module checks the file and then copies it (<see cref="WriteAsync"/>) to its final
/// container under a name no client ever had a link for: changing the upload afterwards changes nothing. Staged files
/// that were never confirmed are deleted after an hour (UploadsCleanupJob).
/// </remarks>
public interface IFileStorage
{
    /// <summary>
    /// A link that can create exactly this file until it expires, and not overwrite it (create-only permission).
    /// It can't limit size or type: check after upload.
    /// </summary>
    Task<SignedLink> CreateUploadLinkAsync(string container, string fileName, TimeSpan validFor, CancellationToken cancellationToken);

    /// <summary>
    /// A read-only link to a private file, valid for a short time. The link fixes how the browser treats the file:
    /// shown inline, with the content type implied by the file name's extension (never the uploader's claim).
    /// </summary>
    Task<SignedLink> CreateReadLinkAsync(string container, string fileName, TimeSpan validFor, CancellationToken cancellationToken);

    /// <summary>The whole file (small files only, e.g. a photo after its size was checked), or null if it doesn't exist.</summary>
    Task<byte[]?> ReadAsync(string container, string fileName, CancellationToken cancellationToken);

    /// <summary>Stores a file written by the server, with the given content type, shown inline. Fails if the name exists.</summary>
    Task WriteAsync(string container, string fileName, byte[] content, string contentType, CancellationToken cancellationToken);

    /// <summary>Deletes every file in the container last modified before <paramref name="before"/>; returns how many.</summary>
    Task<int> DeleteOlderThanAsync(string container, DateTimeOffset before, CancellationToken cancellationToken);

    /// <summary>Size and declared type of an uploaded file, or null if it doesn't exist.</summary>
    Task<StoredFile?> GetAsync(string container, string fileName, CancellationToken cancellationToken);

    Task DeleteAsync(string container, string fileName, CancellationToken cancellationToken);

    /// <summary>
    /// The permanent, unsigned address of a file in a public container (<see cref="FileContainers.IsPublic"/>), e.g. a
    /// gym logo that emails embed. Only for public containers: private files need <see cref="CreateReadLinkAsync"/>.
    /// </summary>
    Uri PublicUrl(string container, string fileName);
}

public sealed record SignedLink(Uri Url, DateTimeOffset ExpiresAt);

public static class FileContainers
{
    /// <summary>Where clients upload to. Nothing is served from here; files are checked and copied elsewhere, or deleted.</summary>
    public const string Uploads = "uploads";

    /// <summary>
    /// Gym logos and hero images: public, because they are public anyway (gym page, app theme) and emails embed the
    /// logo, where a signed link would stop working after minutes. Anyone can read a file whose name they know, but
    /// can't list the container; names are random. Files never change (a new upload gets a new name), so browsers
    /// may cache them for a year.
    /// </summary>
    public const string Branding = "branding";

    public static bool IsPublic(string container) => container == Branding;

    /// <summary>How long an unconfirmed upload may stay in <see cref="Uploads"/>.</summary>
    public static readonly TimeSpan UploadsKeptFor = TimeSpan.FromHours(1);
}

public sealed record StoredFile(long Size, string? ContentType);

/// <summary>Checks a file's real type from its first bytes ("magic numbers"), not from what the uploader claimed.</summary>
public static class FileSignatures
{
    public static string? ImageType(ReadOnlySpan<byte> start) => start switch
    {
        [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, ..] => "image/png",
        [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => "image/webp", // "RIFF" .... "WEBP"
        _ => null,
    };

    /// <summary>File name extension for a checked image type, so the stored name says what the file is.</summary>
    public static string Extension(string contentType) => contentType switch
    {
        "image/jpeg" => ".jpg",
        "image/png" => ".png",
        "image/webp" => ".webp",
        _ => throw new ArgumentOutOfRangeException(nameof(contentType), contentType, "Not a supported image type."),
    };

    /// <summary>Content type implied by a stored file's extension; null for anything unknown.</summary>
    public static string? ContentTypeOf(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".pdf" => "application/pdf",
        _ => null,
    };
}
