using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace LiftArena.Notifications.Push;

/// <summary>Push:* settings. Without <see cref="Enabled"/>, push messages are only logged (local development).</summary>
internal sealed class PushOptions
{
    public const string Section = "Push";

    public bool Enabled { get; set; }

    /// <summary>Optional Expo access token (when "enhanced security for push" is on in the Expo project).</summary>
    public string? AccessToken { get; set; }
}

internal sealed record ExpoMessage(
    [property: JsonPropertyName("to")] string To,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("body")] string Body,
    [property: JsonPropertyName("data")] IReadOnlyDictionary<string, string> Data,
    [property: JsonPropertyName("sound")] string Sound = "default");

internal sealed record ExpoTicket(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("message")] string? Message,
    [property: JsonPropertyName("details")] ExpoDetails? Details);

internal sealed record ExpoDetails([property: JsonPropertyName("error")] string? Error);

/// <summary>
/// Expo's push service (https://exp.host/--/api/v2/push/...): send messages (up to 100 per call) and fetch receipts.
/// A typed HttpClient; tests replace its handler.
/// </summary>
internal sealed class ExpoPushClient(HttpClient http)
{
    public async Task<IReadOnlyList<ExpoTicket>> SendAsync(IReadOnlyList<ExpoMessage> messages, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync("push/send", messages, cancellationToken);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<ExpoResponse<List<ExpoTicket>>>(cancellationToken);
        return body?.Data ?? [];
    }

    public async Task<IReadOnlyDictionary<string, ExpoTicket>> ReceiptsAsync(IReadOnlyList<string> ticketIds, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync("push/getReceipts", new { ids = ticketIds }, cancellationToken);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<ExpoResponse<Dictionary<string, ExpoTicket>>>(cancellationToken);
        return body?.Data ?? [];
    }

    private sealed record ExpoResponse<T>([property: JsonPropertyName("data")] T? Data);
}
