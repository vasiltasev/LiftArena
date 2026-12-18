using System.Globalization;
using System.Resources;
using LiftArena.Notifications.Contracts;
using LiftArena.Notifications.Email;
using LiftArena.Notifications.Email.Templates;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.Notifications.Tests;

public sealed class EmailTemplateTests : IDisposable
{
    private static readonly TimeZoneInfo Skopje = TimeZoneInfo.FindSystemTimeZoneById("Europe/Skopje");
    private static readonly DateTimeOffset Moment = new(2026, 12, 7, 17, 30, 0, TimeSpan.Zero); // 18:30 in Skopje
    private static readonly EmailBranding IronPeak = new("Iron Peak", null, "#B91C1C");

    private readonly ServiceProvider _services = new ServiceCollection()
        .AddLogging()
        .AddLocalization()
        .AddSingleton<EmailRenderer>()
        .BuildServiceProvider();

    public static TheoryData<string, string> TemplatesAndLanguages()
    {
        var data = new TheoryData<string, string>();
        foreach (var template in Samples.Keys)
        {
            data.Add(template, "mk");
            data.Add(template, "en");
        }

        return data;
    }

    private static readonly Dictionary<string, EmailContent> Samples = new()
    {
        ["ConfirmEmail"] = new ConfirmEmailContent(new Uri("https://liftarena.app/confirm?token=abc")),
        ["ResetPassword"] = new ResetPasswordContent(new Uri("https://liftarena.app/reset?token=abc"), TimeSpan.FromMinutes(60)),
        ["StaffInvitation"] = new StaffInvitationContent("Marko", GymRole.Trainer, new Uri("https://liftarena.app/invite?token=abc"), Moment),
        ["Receipt"] = new ReceiptContent("IP-1", Moment, [new ReceiptLine("Monthly", 2, new Money(199_000, "MKD"))], new Money(398_000, "MKD"), ReceiptPaymentMethod.Cash),
        ["SignedWaiver"] = new SignedWaiverContent("Liability waiver", 2, Moment),
    };

    [Theory]
    [MemberData(nameof(TemplatesAndLanguages))]
    public async Task Every_template_renders_in_both_languages_with_branding_and_a_text_part(string template, string language)
    {
        var email = await Render(Samples[template], language);

        email.Subject.ShouldNotBeNullOrWhiteSpace();
        email.Html.ShouldStartWith("<!DOCTYPE html>");
        email.Html.ShouldContain($"lang=\"{language}\"");
        email.Html.ShouldContain("background:#B91C1C"); // gym colour in the header
        email.Html.ShouldContain("Iron Peak");
        email.Html.ShouldNotContain("Role_"); // no missing translation keys leak through
        email.Html.ShouldNotContain("Method_");
        email.Text.ShouldContain(language == "mk" ? "Здраво Ana," : "Hi Ana,");
        email.Text.ShouldNotContain("<");
    }

    [Fact]
    public async Task Texts_come_from_the_email_language_not_the_server_culture()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");

        var mk = await Render(Samples["ConfirmEmail"], "mk");
        var en = await Render(Samples["ConfirmEmail"], "en");

        mk.Subject.ShouldBe("Потврдете ја вашата е-пошта");
        en.Subject.ShouldBe("Confirm your email address");
        CultureInfo.CurrentUICulture.Name.ShouldBe("en-US", "the renderer restores the caller's culture");
    }

    [Fact]
    public async Task Links_and_button_colours_are_right()
    {
        var email = await Render(Samples["ResetPassword"], "en");

        email.Html.ShouldContain("href=\"https://liftarena.app/reset?token=abc\"");
        email.Html.ShouldContain("color:#FFFFFF"); // white text on Iron Peak red (computed, not chosen by the gym)
        email.Text.ShouldContain("Choose a new password (https://liftarena.app/reset?token=abc)");
        email.Text.ShouldContain("This link works for 60 minutes.");
    }

    [Fact]
    public async Task Receipts_show_local_time_culture_money_and_the_no_fiscal_notice()
    {
        var mk = await Render(Samples["Receipt"], "mk");
        var en = await Render(Samples["Receipt"], "en");

        Normalize(mk.Text).ShouldContain("3.980,00 ден.");
        Normalize(mk.Text).ShouldContain("7 декември 2026, 18:30");
        mk.Text.ShouldContain("Готовина");
        Normalize(en.Text).ShouldContain("MKD 3,980.00");
        en.Text.ShouldContain("7 December 2026, 18:30");
        en.Subject.ShouldBe("Receipt IP-1 from Iron Peak");
        mk.Text.ShouldContain("Не е фискална сметка / Not a fiscal receipt");
        en.Text.ShouldContain("Не е фискална сметка / Not a fiscal receipt");
    }

    [Fact]
    public async Task Staff_invitation_names_the_role_in_the_recipients_language()
    {
        (await Render(Samples["StaffInvitation"], "mk")).Text.ShouldContain("Marko ве покани да се приклучите на Iron Peak како тренер.");
        (await Render(Samples["StaffInvitation"], "en")).Text.ShouldContain("Marko invited you to join Iron Peak as trainer.");
    }

    [Fact]
    public void Macedonian_and_English_texts_have_the_same_keys()
    {
        var resources = new ResourceManager("LiftArena.Notifications.Email.EmailText", typeof(EmailRenderer).Assembly);

        var english = Keys(resources, CultureInfo.InvariantCulture);
        var macedonian = Keys(resources, CultureInfo.GetCultureInfo("mk"));

        english.ShouldNotBeEmpty();
        macedonian.ShouldBe(english, ignoreOrder: true);
    }

    [Theory]
    [InlineData("#B91C1C", "#FFFFFF")] // Iron Peak red
    [InlineData("#0F766E", "#FFFFFF")] // Zen Flow teal
    [InlineData("#4F46E5", "#FFFFFF")] // LiftArena indigo
    [InlineData("#F59E0B", "#09090B")] // amber accent: dark text reads better
    [InlineData("#FFFFFF", "#09090B")]
    public void Text_on_the_brand_colour_has_the_better_contrast(string background, string expected)
    {
        BrandColors.OnColor(background).ShouldBe(expected);
        BrandColors.ContrastRatio(background, expected).ShouldBeGreaterThanOrEqualTo(4.5);
    }

    [Fact]
    public void Money_is_formatted_like_the_web_and_mobile_apps()
    {
        // Same expectations as packages/shared/src/format/format.test.ts.
        Normalize(EmailFormat.Money(new Money(199_000, "MKD"), EmailFormat.Culture("mk"))).ShouldBe("1.990,00 ден.");
        Normalize(EmailFormat.Money(new Money(199_000, "MKD"), EmailFormat.Culture("en"))).ShouldBe("MKD 1,990.00");
        Normalize(EmailFormat.Money(new Money(1_990, "JPY"), EmailFormat.Culture("en"))).ShouldBe("JPY 1,990", "no minor unit: never divided by 100");
        Normalize(EmailFormat.Money(new Money(1_990, "KWD"), EmailFormat.Culture("en"))).ShouldBe("KWD 1.990", "three decimals");
    }

    [Fact]
    public void Html_to_text_keeps_structure_and_link_addresses()
    {
        const string html = "<html><head><title>x</title></head><body><p>Hi&nbsp;Ana,</p><p>Go <a href=\"https://a.test/x?y=1&amp;z=2\">here</a></p><table><tr><td>A</td><td>1</td></tr></table></body></html>";

        HtmlToText.Convert(html).ShouldBe("Hi Ana,\n\nGo here (https://a.test/x?y=1&z=2)\n\nA 1");
    }

    [Fact]
    public async Task Receipt_rows_stay_on_one_line_in_the_text_part()
    {
        var text = Normalize((await Render(Samples["Receipt"], "en")).Text);

        text.ShouldContain("Monthly 2 MKD 3,980.00");
        text.ShouldContain("Total MKD 3,980.00");
    }

    public void Dispose() => _services.Dispose();

    private Task<RenderedEmail> Render(EmailContent content, string language) =>
        _services.GetRequiredService<EmailRenderer>().RenderAsync(content, language, "Ana", Skopje, IronPeak);

    private static string Normalize(string text) => text.Replace('\u00A0', ' ').Replace('\u202F', ' ');

    private static List<string> Keys(ResourceManager resources, CultureInfo culture) =>
        resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false)!
            .Cast<System.Collections.DictionaryEntry>()
            .Select(entry => (string)entry.Key)
            .ToList();
}
