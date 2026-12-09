using System.Globalization;
using LiftArena.Waivers.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace LiftArena.Waivers.Pdf;

/// <summary>What goes into a signed waiver's PDF.</summary>
internal sealed record WaiverPdfContent(
    string GymName, string Title, string Body, int Version, string SignedName, DateTimeOffset SignedAt, TimeZoneInfo Zone, string ContentHash,
    string? SignatureSvg, string? GuardianName, string? GuardianSignatureSvg, string Language);

/// <summary>
/// The signed waiver as a PDF (QuestPDF, Community license): the exact text, who signed, when (gym time), the drawn
/// signatures, and the SHA-256 of the text, so anyone can check the copy matches what was signed.
/// </summary>
internal static class WaiverPdf
{
    public static byte[] Generate(WaiverPdfContent c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var mk = c.Language == "mk";
        var culture = CultureInfo.GetCultureInfo(mk ? "mk-MK" : "en-GB");
        var when = TimeZoneInfo.ConvertTime(c.SignedAt, c.Zone).ToString("d MMMM yyyy, HH:mm", culture);

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(2, Unit.Centimetre);
            page.DefaultTextStyle(text => text.FontSize(11));

            page.Header().Column(header =>
            {
                header.Item().Text(c.GymName).FontSize(10).FontColor(Colors.Grey.Darken2);
                header.Item().Text(c.Title).FontSize(18).Bold();
                header.Item().Text(mk ? $"Верзија {c.Version}" : $"Version {c.Version}").FontSize(10).FontColor(Colors.Grey.Darken2);
            });

            page.Content().PaddingVertical(12).Column(body =>
            {
                body.Spacing(8);
                foreach (var paragraph in c.Body.Split('\n'))
                {
                    body.Item().Text(paragraph);
                }

                body.Item().PaddingTop(16).Text(mk ? "Потпишал/а" : "Signed by").Bold();
                body.Item().Text($"{c.SignedName} · {when}");
                if (c.SignatureSvg is not null)
                {
                    body.Item().Height(70).Width(220).Svg(c.SignatureSvg).FitArea(); // a fixed box: the drawing scales inside it
                }

                if (c.GuardianName is not null)
                {
                    body.Item().PaddingTop(8).Text(mk ? "Родител / старател" : "Parent / guardian").Bold();
                    body.Item().Text(c.GuardianName);
                    if (c.GuardianSignatureSvg is not null)
                    {
                        body.Item().Height(70).Width(220).Svg(c.GuardianSignatureSvg).FitArea();
                    }
                }
            });

            page.Footer().Column(footer =>
            {
                footer.Item().Text($"SHA-256: {c.ContentHash}").FontSize(7).FontColor(Colors.Grey.Darken1);
                footer.Item().Text(mk ? "Издадено од LiftArena" : "Issued by LiftArena").FontSize(7).FontColor(Colors.Grey.Darken1);
            });
        })).GeneratePdf();
    }
}
