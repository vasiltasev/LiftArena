using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Waivers.Domain;

/// <summary>
/// The gym's waiver (#39). The owner edits one draft (no <see cref="PublishedAt"/>); publishing gives it the next
/// version number and makes it the active one. A published version never changes: what people signed must stay
/// exactly what they read.
/// </summary>
internal sealed class WaiverTemplate : Entity, ITenantScoped
{
    private WaiverTemplate(Guid gymId, string title, string body)
    {
        GymId = gymId;
        Title = title;
        Body = body;
    }

    public Guid GymId { get; private set; }

    /// <summary>0 while a draft; 1, 2, 3, ... once published.</summary>
    public int Version { get; private set; }

    public string Title { get; private set; }

    public string Body { get; private set; }

    /// <summary>People who signed an older version must sign this one before their next entry.</summary>
    public bool RequiresResign { get; private set; }

    public DateTimeOffset? PublishedAt { get; private set; }

    /// <summary>The version members sign now; false for drafts and for versions replaced by a newer one.</summary>
    public bool IsActive { get; private set; }

    public static WaiverTemplate Draft(Guid gymId, string title, string body, bool requiresResign) =>
        new(gymId, title.Trim(), body.Trim()) { RequiresResign = requiresResign };

    public void ChangeDraft(string title, string body, bool requiresResign)
    {
        if (PublishedAt is not null)
        {
            throw new InvalidOperationException("A published waiver never changes.");
        }

        Title = title.Trim();
        Body = body.Trim();
        RequiresResign = requiresResign;
    }

    public void Publish(int version, DateTimeOffset at)
    {
        Version = version;
        PublishedAt = at;
        IsActive = true;
    }

    public void Retire() => IsActive = false;

    /// <summary>SHA-256 of exactly what is signed (title, blank line, text), as lowercase hex.</summary>
    public string ContentHash() => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{Title}\n\n{Body}")));
}

/// <summary>A drawn signature as the phone sends it: the canvas size and the strokes as SVG path data.</summary>
internal sealed partial record DrawnSignature(int Width, int Height, IReadOnlyList<string> Strokes)
{
    /// <summary>Path data only: move / line / curve commands and numbers. No markup can get in.</summary>
    [GeneratedRegex(@"^[MLQCmlqc0-9 .,\-]{1,20000}$")]
    public static partial Regex PathData();

    public bool IsValid() =>
        Width is > 0 and <= 4000 && Height is > 0 and <= 4000 && Strokes.Count is > 0 and <= 500 && Strokes.All(s => PathData().IsMatch(s));

    /// <summary>The SVG file, built by the server from validated path data (the client never sends markup).</summary>
    public string ToSvg()
    {
        var paths = string.Concat(Strokes.Select(d => $"<path d=\"{d}\"/>"));
        return string.Create(CultureInfo.InvariantCulture,
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {Width} {Height}\" width=\"{Width}\" height=\"{Height}\"><g fill=\"none\" stroke=\"#111111\" stroke-width=\"3\" stroke-linecap=\"round\" stroke-linejoin=\"round\">{paths}</g></svg>");
    }
}

/// <summary>
/// One person's signature on one version (#39): who, when, from where, the hash of exactly what they read, a drawn
/// signature (mobile) or just the typed name (web), and a guardian for people under 18. The PDF copy is made after
/// saving, in the background, and emailed.
/// </summary>
internal sealed class SignedWaiver : Entity, ITenantScoped
{
    private SignedWaiver(Guid gymId, Guid gymUserId, Guid waiverTemplateId, int version, string signedName, string contentHash)
    {
        GymId = gymId;
        GymUserId = gymUserId;
        WaiverTemplateId = waiverTemplateId;
        Version = version;
        SignedName = signedName;
        ContentHash = contentHash;
    }

    public Guid GymId { get; private set; }

    public Guid GymUserId { get; private set; }

    public Guid WaiverTemplateId { get; private set; }

    public int Version { get; private set; }

    public string SignedName { get; private set; }

    /// <summary>File name of the drawn signature (SVG) in the private signatures container; null for a typed signature.</summary>
    public string? SignatureBlob { get; private set; }

    public string ContentHash { get; private set; }

    public string? GuardianName { get; private set; }

    public string? GuardianSignatureBlob { get; private set; }

    public DateTimeOffset SignedAt { get; private set; }

    public string? IpAddress { get; private set; }

    /// <summary>The PDF copy in the private waivers container, once generated.</summary>
    public string? PdfBlob { get; private set; }

    public static SignedWaiver Sign(
        WaiverTemplate template, Guid gymUserId, string signedName, string? signatureBlob, string? guardianName, string? guardianSignatureBlob,
        string? ipAddress, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(template);
        var signed = new SignedWaiver(template.GymId, gymUserId, template.Id, template.Version, signedName.Trim(), template.ContentHash())
        {
            SignatureBlob = signatureBlob,
            GuardianName = string.IsNullOrWhiteSpace(guardianName) ? null : guardianName.Trim(),
            GuardianSignatureBlob = guardianSignatureBlob,
            SignedAt = at,
            IpAddress = ipAddress,
        };
        signed.Raise(new WaiverSigned(signed.Id, at));
        return signed;
    }

    /// <summary>The stored SVG files of drawn signatures (named after this signature's ID).</summary>
    public void AttachSignatures(string? signatureBlob, string? guardianSignatureBlob)
    {
        SignatureBlob = signatureBlob;
        GuardianSignatureBlob = guardianSignatureBlob;
    }

    public void AttachPdf(string blob) => PdfBlob = blob;
}

/// <summary>Internal: Waivers' own handler makes the PDF and emails it.</summary>
[EventName("waivers.waiver_signed")]
internal sealed record WaiverSigned(Guid SignedWaiverId, DateTimeOffset OccurredAt) : IDomainEvent;

internal static class WaiverRules
{
    public const int AdultAge = 18;

    /// <summary>Age on a date, in whole years (birthday not reached yet = one less).</summary>
    public static int AgeOn(DateOnly dateOfBirth, DateOnly day)
    {
        var age = day.Year - dateOfBirth.Year;
        return dateOfBirth > day.AddYears(-age) ? age - 1 : age;
    }

    /// <summary>
    /// Whether a person's latest signature covers the active version: the same version, or an older one when the newer
    /// version didn't ask people to sign again (any version since theirs with RequiresResign means they must).
    /// </summary>
    public static bool Covers(IReadOnlyList<WaiverTemplate> published, int? signedVersion)
    {
        if (published.Count == 0)
        {
            return true; // the gym has no waiver: nothing to sign
        }

        if (signedVersion is not { } version)
        {
            return false;
        }

        return !published.Any(t => t.Version > version && t.RequiresResign);
    }
}

internal static class WaiverErrors
{
    public static readonly Error NoWaiver = Error.NotFound("waivers.no_waiver", "This gym has no waiver to sign.");

    /// <summary>The app showed an older version than the one active now: show the new text and sign again.</summary>
    public static readonly Error WaiverChanged = Error.Conflict("waivers.waiver_changed", "The waiver changed. Read the new version and sign again.");

    public static readonly Error NoDraft = Error.NotFound("waivers.no_draft", "There is no draft to publish.");

    public static readonly Error AlreadySigned = Error.Conflict("waivers.already_signed", "You already signed this version.");

    public static readonly Error MemberNotFound = Error.NotFound("tenancy.member_not_found", "No such member at this gym.");

    public const string GuardianRequired = "waivers.guardian_required";
    public const string GuardianSignatureRequired = "waivers.guardian_signature_required";
    public const string SignatureInvalid = "waivers.signature_invalid";
}
