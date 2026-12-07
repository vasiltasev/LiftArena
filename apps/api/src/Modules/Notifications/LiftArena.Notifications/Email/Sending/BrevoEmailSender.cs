using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace LiftArena.Notifications.Email.Sending;

/// <summary>
/// Brevo's transactional email API (POST /v3/smtp/email) with a typed HttpClient. IHttpClientFactory owns the
/// HttpClient and its handlers (base address and the api-key header are set at registration), so connections are pooled
/// and DNS changes are picked up, which a hand-made static HttpClient would miss. Brevo's own SDK is outdated, and the
/// call is one JSON POST.
/// </summary>
internal sealed class BrevoEmailSender(HttpClient http) : IEmailSender
{
    public string Name => "brevo";

    public async Task<string?> SendAsync(OutgoingEmail email, CancellationToken cancellationToken)
    {
        var request = new BrevoEmail(
            new BrevoAddress(email.FromAddress, email.FromName),
            [new BrevoAddress(email.To, email.ToName)],
            email.Subject,
            email.Html,
            email.Text,
            email.Attachments.Count == 0
                ? null
                : email.Attachments.Select(a => new BrevoAttachment(a.FileName, Convert.ToBase64String(a.Content))).ToList());

        using var response = await http.PostAsJsonAsync("smtp/email", request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            // Brevo answers {"code":"...","message":"..."}; kept in the error so the delivery log shows why.
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new EmailSendException($"Brevo answered {(int)response.StatusCode}: {body}");
        }

        var result = await response.Content.ReadFromJsonAsync<BrevoResult>(cancellationToken);
        return result?.MessageId;
    }

    private sealed record BrevoEmail(
        [property: JsonPropertyName("sender")] BrevoAddress Sender,
        [property: JsonPropertyName("to")] IReadOnlyList<BrevoAddress> To,
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("htmlContent")] string HtmlContent,
        [property: JsonPropertyName("textContent")] string TextContent,
        [property: JsonPropertyName("attachment"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        IReadOnlyList<BrevoAttachment>? Attachment);

    private sealed record BrevoAddress(
        [property: JsonPropertyName("email")] string Email,
        [property: JsonPropertyName("name"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name);

    private sealed record BrevoAttachment(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("content")] string Content);

    private sealed record BrevoResult([property: JsonPropertyName("messageId")] string? MessageId);
}
