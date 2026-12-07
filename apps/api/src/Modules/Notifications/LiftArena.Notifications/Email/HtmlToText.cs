using System.Net;
using System.Text.RegularExpressions;

namespace LiftArena.Notifications.Email;

/// <summary>
/// The plain-text part of every email, derived from its HTML (spam filters and some readers prefer a text version).
/// Our templates are simple and known, so a few rules are enough: blocks become line breaks, links keep their address.
/// </summary>
internal static partial class HtmlToText
{
    public static string Convert(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var text = Head().Replace(html, string.Empty);

        // As in a browser, source line breaks and indentation mean nothing; only the tags below create new lines.
        text = Whitespace().Replace(text, " ");
        text = Link().Replace(text, m =>
        {
            var url = WebUtility.HtmlDecode(m.Groups["url"].Value);
            var label = WebUtility.HtmlDecode(Tag().Replace(m.Groups["label"].Value, string.Empty)).Trim();
            return label == url || label.Length == 0 ? url : $"{label} ({url})";
        });
        text = LineBreak().Replace(text, "\n");
        text = BlockEnd().Replace(text, "\n\n");
        text = CellEnd().Replace(text, "   ");
        text = WebUtility.HtmlDecode(Tag().Replace(text, string.Empty));

        var lines = text.Split('\n').Select(line => Spaces().Replace(line, " ").Trim());
        return ManyBlankLines().Replace(string.Join('\n', lines), "\n\n").Trim();
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"<head.*?</head>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Head();

    [GeneratedRegex("""<a\s[^>]*href="(?<url>[^"]*)"[^>]*>(?<label>.*?)</a>""", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Link();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreak();

    [GeneratedRegex(@"</(p|tr|h[1-6]|div|table)>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEnd();

    [GeneratedRegex(@"</td>", RegexOptions.IgnoreCase)]
    private static partial Regex CellEnd();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"[ \t\u00A0]+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex ManyBlankLines();
}
