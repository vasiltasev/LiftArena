using System.Text;
using LiftArena.CheckIn.Domain;

namespace LiftArena.CheckIn.Tests;

public sealed class QrCodesTests
{
    private static readonly byte[] MasterKey = Encoding.UTF8.GetBytes("test-master-key-0123456789-0123456789");
    private static readonly Guid Person = Guid.Parse("0193a5b2-7c41-7d2e-9f10-123456789abc");
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 18, 0, 15, TimeSpan.Zero);

    private static string CodeAt(DateTimeOffset at, int version = 1, Guid? person = null)
    {
        var who = person ?? Person;
        return QrCodes.Code(QrCodes.Secret(MasterKey, who, version), version, who, QrCodes.WindowAt(at), CodePurpose.Entry);
    }

    private static bool Accepts(string code, DateTimeOffset now) =>
        QrCodes.Parse(code) is { } parsed && QrCodes.IsFresh(parsed, now) && QrCodes.HasValidSignature(parsed, MasterKey);

    [Fact]
    public void A_code_made_now_is_accepted_and_names_the_person_and_version()
    {
        var parsed = QrCodes.Parse(CodeAt(Now, version: 3)).ShouldNotBeNull();
        parsed.GymUserId.ShouldBe(Person);
        parsed.Version.ShouldBe(3);
        parsed.Purpose.ShouldBe(CodePurpose.Entry);
        Accepts(CodeAt(Now, version: 3), Now).ShouldBeTrue();
    }

    [Fact]
    public void Neighbouring_windows_pass_for_clock_drift_but_older_codes_expire()
    {
        Accepts(CodeAt(Now.AddSeconds(-30)), Now).ShouldBeTrue();
        Accepts(CodeAt(Now.AddSeconds(30)), Now).ShouldBeTrue();
        Accepts(CodeAt(Now.AddSeconds(-60)), Now).ShouldBeFalse(); // a screenshot from a minute ago
        Accepts(CodeAt(Now.AddSeconds(60)), Now).ShouldBeFalse();
    }

    [Fact]
    public void A_reset_version_makes_codes_from_the_old_secret_fail()
    {
        var oldSecret = QrCodes.Secret(MasterKey, Person, 1);
        var forged = QrCodes.Code(oldSecret, 2, Person, QrCodes.WindowAt(Now), CodePurpose.Entry); // old secret, new version number
        Accepts(forged, Now).ShouldBeFalse();
    }

    [Fact]
    public void Tampering_with_any_part_breaks_the_signature()
    {
        var code = CodeAt(Now);
        var parts = code.Split('.');
        Accepts(string.Join('.', parts[0], Guid.CreateVersion7().ToString("N"), parts[2], parts[3], parts[4]), Now).ShouldBeFalse(); // someone else
        Accepts(string.Join('.', parts[0], parts[1], parts[2], "T", parts[4]), Now).ShouldBeFalse(); // entry code used as time clock
        QrCodes.HasValidSignature(QrCodes.Parse(code)!, Encoding.UTF8.GetBytes("another-master-key-0123456789-01234")).ShouldBeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://liftarena.pages.dev/g/iron-peak")]
    [InlineData("1.not-a-guid.123.E.abc")]
    [InlineData("1.0193a5b27c417d2e9f10123456789abc.123.X.abc")]
    [InlineData("-1.0193a5b27c417d2e9f10123456789abc.123.E.abc")]
    [InlineData("1.0193a5b27c417d2e9f10123456789abc.123.E.")]
    public void Anything_that_isnt_a_code_is_not_parsed(string? text) => QrCodes.Parse(text).ShouldBeNull();

    [Fact]
    public void Shared_test_vector_matches_the_phone()
    {
        // The same numbers are in apps/mobile/src/checkin/code.test.ts: if one side changes the format, both tests fail.
        var secret = QrCodes.Secret(MasterKey, Person, 1);
        Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(secret).ShouldBe(SecretVector);
        QrCodes.Code(secret, 1, Person, 59_366_400, CodePurpose.Entry).ShouldBe(CodeVector);
        QrCodes.Code(secret, 1, Person, 59_366_400, CodePurpose.TimeClock).ShouldBe(TimeClockVector); // #131: staff clock in / out
    }

    internal const string SecretVector = "fBuSB6tP0Fl3EqGpVstRTu4c0wirJGFE2lwxJoZqz-Q";
    internal const string CodeVector = "1.0193a5b27c417d2e9f10123456789abc.59366400.E.8AAcAr3DTmLDY9u5zu_Lkw";
    internal const string TimeClockVector = "1.0193a5b27c417d2e9f10123456789abc.59366400.T.beyin7uYMXGINOElGaQxVA";
}
