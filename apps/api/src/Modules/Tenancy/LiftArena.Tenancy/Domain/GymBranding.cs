using System.Text.RegularExpressions;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Tenancy.Domain;

/// <summary>
/// What a gym chooses for its look (#23, DESIGN.md "Brand slots"): three colors and a heading font. Everything else
/// (text on brand colors, hover, the lightened dark-mode primary) is computed by the apps, so a gym can't pick an
/// unreadable combination. <see cref="Version"/> (Postgres xmin) changes on every save: it is the ETag for the form and
/// the theme version the phone compares before downloading the theme again.
/// Logo and hero image are files in the public "branding" container; only their names are stored here.
/// </summary>
internal sealed partial class GymBranding : Audited, ITenantScoped, IVersioned
{
    /// <summary>DESIGN.md heading font presets, all from Google Fonts with Cyrillic.</summary>
    public static readonly IReadOnlyList<string> FontPresets =
        ["Inter", "Manrope", "Montserrat", "Roboto", "Rubik", "Nunito Sans", "IBM Plex Sans", "Open Sans"];

    private GymBranding(Guid gymId, string primaryColor, string secondaryColor, string accentColor, string fontFamily)
    {
        GymId = gymId;
        PrimaryColor = primaryColor;
        SecondaryColor = secondaryColor;
        AccentColor = accentColor;
        FontFamily = fontFamily;
    }

    public Guid GymId { get; private set; }

    public string PrimaryColor { get; private set; }

    public string SecondaryColor { get; private set; }

    public string AccentColor { get; private set; }

    public string FontFamily { get; private set; }

    /// <summary>File name in the public branding container, e.g. "{gymId}/logo-{id}.png". Null: the gym's name is shown.</summary>
    public string? LogoBlob { get; private set; }

    /// <summary>Wide photo for the public gym page and the app's home screen.</summary>
    public string? HeroBlob { get; private set; }

    public uint Version { get; private set; }

    /// <summary>LiftArena's neutral brand (DESIGN.md), for gyms that haven't chosen yet.</summary>
    public static GymBranding Default(Guid gymId) => new(gymId, "#4F46E5", "#1E1B4B", "#F59E0B", "Inter");

    public static GymBranding Create(Guid gymId, string primary, string secondary, string accent, string font) =>
        new(gymId, Normalize(primary), Normalize(secondary), Normalize(accent), font);

    public void Change(string primary, string secondary, string accent, string font)
    {
        PrimaryColor = Normalize(primary);
        SecondaryColor = Normalize(secondary);
        AccentColor = Normalize(accent);
        FontFamily = font;
    }

    /// <summary>Sets or removes (null) an image; returns the file it replaced, for the caller to delete after saving.</summary>
    public string? ReplaceImage(BrandingImage image, string? blob)
    {
        var previous = image == BrandingImage.Logo ? LogoBlob : HeroBlob;
        if (image == BrandingImage.Logo)
        {
            LogoBlob = blob;
        }
        else
        {
            HeroBlob = blob;
        }

        return previous;
    }

    public static bool IsHexColor(string? value) => value is not null && HexColor().IsMatch(value);

    /// <summary>Stored one way ("#B91C1C"), so comparisons and caches don't see "#b91c1c" as a change.</summary>
    private static string Normalize(string color) => color.ToUpperInvariant();

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();
}

internal enum BrandingImage
{
    Logo,
    Hero,
}
