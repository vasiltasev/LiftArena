using System.Globalization;
using LiftArena.Notifications.Contracts;
using LiftArena.Notifications.Email.Templates;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;

namespace LiftArena.Notifications.Email;

internal sealed record RenderedEmail(string Subject, string Html, string Text);

/// <summary>
/// Turns template data into subject + HTML + plain text. The templates are Razor components rendered with
/// <see cref="HtmlRenderer"/> (.NET 8+): components outside Blazor, straight to an HTML string, with the same compile-time
/// checks as any Razor page. Texts come from EmailText.resx for the email's language, not the server's.
/// </summary>
internal sealed class EmailRenderer(IServiceScopeFactory scopes, ILoggerFactory loggerFactory)
{
    public async Task<RenderedEmail> RenderAsync(
        EmailContent content, string language, string? recipientName, TimeZoneInfo zone, EmailBranding branding)
    {
        var culture = EmailFormat.Culture(language);
        var previous = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture; // IStringLocalizer reads the UI culture

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var text = scope.ServiceProvider.GetRequiredService<IStringLocalizer<EmailText>>();
            var (component, subject) = Describe(content, text, branding);
            var frame = new EmailFrame(subject, recipientName, language, zone, branding);

            await using var renderer = new HtmlRenderer(scope.ServiceProvider, loggerFactory);
            var html = await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var output = await renderer.RenderComponentAsync(
                    component,
                    ParameterView.FromDictionary(new Dictionary<string, object?> { ["Frame"] = frame, ["Model"] = content }));
                return output.ToHtmlString();
            });

            html = "<!DOCTYPE html>" + html;
            return new RenderedEmail(subject, html, HtmlToText.Convert(html));
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = previous;
        }
    }

    /// <summary>One line per template: which component, and its subject.</summary>
    private static (Type Component, string Subject) Describe(EmailContent content, IStringLocalizer<EmailText> text, EmailBranding branding) =>
        content switch
        {
            ConfirmEmailContent => (typeof(ConfirmEmailTemplate), text["ConfirmEmail_Subject"]),
            ResetPasswordContent => (typeof(ResetPasswordTemplate), text["ResetPassword_Subject"]),
            AccountExistsContent => (typeof(AccountExistsTemplate), text["AccountExists_Subject", branding.Name]),
            StaffInvitationContent invitation => (typeof(StaffInvitationTemplate), text["StaffInvitation_Subject", invitation.InvitedByName, branding.Name]),
            ReceiptContent receipt => (typeof(ReceiptTemplate), text["Receipt_Subject", receipt.ReceiptNumber, branding.Name]),
            SignedWaiverContent => (typeof(SignedWaiverTemplate), text["SignedWaiver_Subject", branding.Name]),
            NotificationContent notification => (typeof(NotificationTemplate), $"{notification.Title} · {branding.Name}"),
            TrialEndingContent trial => (typeof(TrialEndingTemplate), trial.DaysLeft == 1 ? text["TrialEnding_SubjectOne", branding.Name] : text["TrialEnding_Subject", branding.Name, trial.DaysLeft]),
            _ => throw new ArgumentException($"No email template for {content.GetType().Name}.", nameof(content)),
        };

    /// <summary>Template name stored in the delivery log, e.g. "ConfirmEmail".</summary>
    public static string TemplateName(EmailContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var name = content.GetType().Name;
        return name.EndsWith("Content", StringComparison.Ordinal) ? name[..^"Content".Length] : name;
    }
}
