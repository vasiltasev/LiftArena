using System.Net;
using System.Text.Json;
using LiftArena.Notifications.Contracts;
using LiftArena.Notifications.Email.Sending;

namespace LiftArena.Notifications.Tests;

public sealed class EmailSenderTests
{
    private static readonly OutgoingEmail Email = new(
        "no-reply@liftarena.app", "LiftArena", "ana@example.com", "Ana", "Subject", "<p>Hi</p>", "Hi",
        [new EmailAttachment("waiver.pdf", "application/pdf", [1, 2, 3])]);

    [Fact]
    public async Task Brevo_gets_the_transactional_email_json_and_returns_the_message_id()
    {
        var handler = new RecordingHandler(HttpStatusCode.Created, """{"messageId":"<abc@smtp-relay.brevo.com>"}""");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.brevo.com/v3/") };

        var id = await new BrevoEmailSender(http).SendAsync(Email, TestContext.Current.CancellationToken);

        id.ShouldBe("<abc@smtp-relay.brevo.com>");
        handler.Request!.RequestUri!.ToString().ShouldBe("https://api.brevo.com/v3/smtp/email");
        using var json = JsonDocument.Parse(handler.Body!);
        var root = json.RootElement;
        root.GetProperty("sender").GetProperty("email").GetString().ShouldBe("no-reply@liftarena.app");
        root.GetProperty("to")[0].GetProperty("email").GetString().ShouldBe("ana@example.com");
        root.GetProperty("htmlContent").GetString().ShouldBe("<p>Hi</p>");
        root.GetProperty("textContent").GetString().ShouldBe("Hi");
        root.GetProperty("attachment")[0].GetProperty("content").GetString().ShouldBe("AQID"); // base64 of 1,2,3
    }

    [Fact]
    public async Task A_Brevo_error_is_thrown_with_its_message_so_the_outbox_retries_and_the_log_shows_why()
    {
        var handler = new RecordingHandler(HttpStatusCode.Unauthorized, """{"code":"unauthorized","message":"Key not found"}""");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.brevo.com/v3/") };

        var error = await Should.ThrowAsync<EmailSendException>(() => new BrevoEmailSender(http).SendAsync(Email, TestContext.Current.CancellationToken));

        error.Message.ShouldContain("401");
        error.Message.ShouldContain("Key not found");
    }

    [Fact]
    public void Smtp_messages_have_html_text_and_attachments()
    {
        using var message = SmtpEmailSender.ToMime(Email);

        message.Subject.ShouldBe("Subject");
        message.HtmlBody.ShouldBe("<p>Hi</p>");
        message.TextBody.ShouldBe("Hi");
        message.Attachments.ShouldHaveSingleItem().ContentDisposition!.FileName.ShouldBe("waiver.pdf");
    }

    private sealed class RecordingHandler(HttpStatusCode status, string response) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(response, System.Text.Encoding.UTF8, "application/json") };
        }
    }
}
