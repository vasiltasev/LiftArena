using System.Globalization;
using LiftArena.SharedKernel.Domain;

namespace LiftArena.Notifications.Email.Templates;

// Razor always compiles components as public classes, so the types their parameters use are public too. This namespace
// is the module's one exception to "everything internal" (see the architecture tests); nothing outside the module uses it.

/// <summary>Everything a template needs besides its own data: who it's for, in which language, with whose branding.</summary>
public sealed record EmailFrame(
    string Subject,
    string? RecipientName,
    string Language,
    TimeZoneInfo TimeZone,
    EmailBranding Branding)
{
    public CultureInfo Culture => EmailFormat.Culture(Language);
}

/// <summary>
/// The look of an email. Gym emails use the gym's name; logo and colours come with GymBranding (#23), until then
/// LiftArena's neutral indigo. Account emails without a gym always use LiftArena's brand.
/// </summary>
public sealed record EmailBranding(string Name, Uri? LogoUrl, string PrimaryColor)
{
    public const string LiftArenaPrimary = "#4F46E5";

    public static EmailBranding LiftArena { get; } = new("LiftArena", null, LiftArenaPrimary);

    /// <summary>Text colour on the primary colour: white or near-black, whichever contrasts more (DESIGN.md).</summary>
    public string OnPrimaryColor => BrandColors.OnColor(PrimaryColor);
}

/// <summary>Fixed neutral colours of the light theme (design/DESIGN.md). Emails don't get dark mode: clients differ too much.</summary>
public static class EmailColors
{
    public const string Canvas = "#FAFAFA";
    public const string Surface = "#FFFFFF";
    public const string Border = "#E4E4E7";
    public const string Text = "#18181B";
    public const string TextSecondary = "#52525B";
    public const string TextMuted = "#71717A";
}

/// <summary>
/// WCAG contrast, the same rule as <c>computeBrand</c> in packages/shared/src/theme (C# port, tested with the same
/// colours): text on a brand colour is white or near-black (#09090B), whichever has the higher contrast ratio.
/// </summary>
public static class BrandColors
{
    public const string White = "#FFFFFF";
    public const string NearBlack = "#09090B";

    public static string OnColor(string background) =>
        ContrastRatio(background, White) >= ContrastRatio(background, NearBlack) ? White : NearBlack;

    public static double ContrastRatio(string a, string b)
    {
        var (l1, l2) = (RelativeLuminance(a), RelativeLuminance(b));
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    /// <summary>WCAG 2 relative luminance of a #RRGGBB colour.</summary>
    public static double RelativeLuminance(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        var value = hex.TrimStart('#');
        if (value.Length != 6 || !int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            throw new ArgumentException($"Not a #RRGGBB colour: '{hex}'.", nameof(hex));
        }

        static double Channel(int c)
        {
            var s = c / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel((rgb >> 16) & 0xFF)) + (0.7152 * Channel((rgb >> 8) & 0xFF)) + (0.0722 * Channel(rgb & 0xFF));
    }
}

/// <summary>
/// Culture formatting for emails, matching packages/shared/src/format: mk → mk-MK, en → en-GB (24-hour clock, day
/// before month), money "1.990,00 ден." / "MKD 1,990.00". Never hand-built strings.
/// </summary>
public static class EmailFormat
{
    private static readonly CultureInfo Macedonian = CultureInfo.GetCultureInfo("mk-MK");
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");

    public static CultureInfo Culture(string language) => language == "mk" ? Macedonian : English;

    public static string Money(Money money, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        var value = money.ToMajorUnits().ToString($"N{LiftArena.SharedKernel.Domain.Money.MinorUnits(money.Currency)}", culture);

        // A non-breaking space keeps amount and currency on one line.
        return culture.TwoLetterISOLanguageName == "mk"
            ? $"{value} {(money.Currency == "MKD" ? "ден." : money.Currency)}"
            : $"{money.Currency} {value}";
    }

    public static string DateTime(DateTimeOffset moment, TimeZoneInfo zone, CultureInfo culture) =>
        TimeZoneInfo.ConvertTime(moment, zone).ToString("d MMMM yyyy, HH:mm", culture);

    public static string Date(DateTimeOffset moment, TimeZoneInfo zone, CultureInfo culture) =>
        TimeZoneInfo.ConvertTime(moment, zone).ToString("d MMMM yyyy", culture);
}
