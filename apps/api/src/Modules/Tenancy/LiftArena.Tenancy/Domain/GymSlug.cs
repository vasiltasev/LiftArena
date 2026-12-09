using System.Text.RegularExpressions;

namespace LiftArena.Tenancy.Domain;

/// <summary>
/// The gym's public address, /g/{slug}. Latin lowercase letters, digits and single hyphens, 3–50 characters. The apps
/// suggest one from the name (Macedonian Cyrillic is transliterated); the server only checks the result. Words the
/// LiftArena site itself might use one day are reserved, so a gym can't take e.g. /g/admin and look official.
/// </summary>
internal static partial class GymSlug
{
    public const int MinLength = 3;
    public const int MaxLength = 50;

    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "about", "account", "admin", "api", "app", "assets", "auth", "blog", "cdn", "create", "dashboard", "demo", "docs",
        "email", "g", "gym", "gyms", "help", "kiosk", "liftarena", "login", "logout", "mail", "me", "new", "onboarding",
        "pricing", "privacy", "public", "register", "settings", "sign-in", "sign-up", "signin", "signup", "static",
        "status", "support", "terms", "test", "www",
    };

    public static bool HasValidFormat(string? slug) =>
        slug is { Length: >= MinLength and <= MaxLength } && Pattern().IsMatch(slug);

    public static bool IsReserved(string slug) => Reserved.Contains(slug);

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex Pattern();
}
