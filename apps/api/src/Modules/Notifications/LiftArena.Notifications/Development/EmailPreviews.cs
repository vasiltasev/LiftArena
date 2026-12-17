using LiftArena.Notifications.Contracts;
using LiftArena.Notifications.Email;
using LiftArena.Notifications.Email.Templates;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace LiftArena.Notifications.Development;

/// <summary>
/// Development only: every template in the browser with sample data, e.g. /dev/emails/receipt?lang=mk&amp;brand=%23B91C1C.
/// Renders, never sends. Mapped by the host only in Development and hidden from the OpenAPI document.
/// </summary>
internal static class EmailPreviews
{
    private static readonly DateTimeOffset Sample = new(2026, 12, 7, 17, 30, 0, TimeSpan.Zero);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/dev/emails", () => TypedResults.Content(Index(), "text/html; charset=utf-8")).ExcludeFromDescription();

        // Typed results: the lambda's return type says exactly what it can answer (HTML or 404), and ASP.NET would
        // document it from that if the endpoint weren't hidden.
        app.MapGet("/dev/emails/{template}", async Task<Results<ContentHttpResult, NotFound>> (
                string template, string? lang, string? brand, string? text, EmailRenderer renderer) =>
            {
                if (SampleContent(template) is not { } content)
                {
                    return TypedResults.NotFound();
                }

                var branding = brand is { Length: 7 } color
                    ? new EmailBranding("Iron Peak", null, color)
                    : EmailBranding.LiftArena;
                var email = await renderer.RenderAsync(
                    content, lang == "en" ? "en" : "mk", "Ana", TimeZoneInfo.FindSystemTimeZoneById("Europe/Skopje"), branding);

                return text is not null
                    ? TypedResults.Content($"Subject: {email.Subject}\n\n{email.Text}", "text/plain; charset=utf-8")
                    : TypedResults.Content(email.Html, "text/html; charset=utf-8");
            })
            .ExcludeFromDescription();
    }

    private static EmailContent? SampleContent(string template) => template switch
    {
        "confirm-email" => new ConfirmEmailContent(new Uri("https://liftarena.app/confirm?token=sample")),
        "reset-password" => new ResetPasswordContent(new Uri("https://liftarena.app/reset?token=sample"), TimeSpan.FromHours(1)),
        "account-exists" => new AccountExistsContent(new Uri("https://liftarena.app/sign-in"), new Uri("https://liftarena.app/forgot-password")),
        "staff-invitation" => new StaffInvitationContent("Marko Petrovski", GymRole.Trainer, new Uri("https://liftarena.app/invite?token=sample"), Sample.AddDays(7)),
        "receipt" => new ReceiptContent(
            "IP-2026-000123",
            Sample,
            [
                new ReceiptLine("Месечна членарина со тренер", 1, new Money(299_000, "MKD")),
                new ReceiptLine("Протеински бар", 2, new Money(12_000, "MKD")),
            ],
            new Money(323_000, "MKD"),
            ReceiptPaymentMethod.Cash),
        "signed-waiver" => new SignedWaiverContent("Изјава за одговорност", 2, Sample),
        "notification" => new NotificationContent("Class cancelled: Spin", "Thu 18 Dec 18:00. Too few people booked. Your class was given back.", new Uri("https://liftarena.app/account#notifications")),
        "trial-ending" => new TrialEndingContent(4, Sample.AddDays(4), new Uri("https://liftarena.app/dashboard/settings/subscription")),
        _ => null,
    };

    private static string Index() => """
        <!doctype html><meta charset="utf-8"><title>Email previews</title>
        <body style="font-family:system-ui;padding:24px;line-height:1.8">
        <h1>Email previews</h1>
        <p>Add <code>?lang=en</code>, <code>&amp;brand=%23B91C1C</code> (a gym colour) or <code>&amp;text</code> (plain-text part).</p>
        <ul>
        <li><a href="/dev/emails/confirm-email">confirm-email</a></li>
        <li><a href="/dev/emails/reset-password">reset-password</a></li>
        <li><a href="/dev/emails/account-exists">account-exists</a></li>
        <li><a href="/dev/emails/staff-invitation?brand=%23B91C1C">staff-invitation</a></li>
        <li><a href="/dev/emails/receipt?brand=%230F766E">receipt</a></li>
        <li><a href="/dev/emails/signed-waiver">signed-waiver</a></li>
        <li><a href="/dev/emails/trial-ending">trial-ending</a></li>
        <li><a href="/dev/emails/notification">notification</a></li>
        </ul>
        """;
}
