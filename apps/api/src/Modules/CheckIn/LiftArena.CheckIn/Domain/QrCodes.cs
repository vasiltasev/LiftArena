using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace LiftArena.CheckIn.Domain;

/// <summary>What a QR code is for: E = entry (members), T = staff time clock (Phase 2).</summary>
internal enum CodePurpose
{
    Entry,
    TimeClock,
}

internal sealed record ParsedCode(int Version, Guid GymUserId, long Window, CodePurpose Purpose, string Signature);

/// <summary>
/// Rotating QR codes, TOTP-style (ADR 0006), as pure functions so every rule is unit-tested:
/// <list type="bullet">
/// <item>secret = HMAC-SHA256(master key, "gymUserId:version"): derived, never stored; a new version kills old codes;</item>
/// <item>window = Unix seconds / 30;</item>
/// <item>code = "version.gymUserId.window.E.signature", signature = the first 16 bytes of
/// HMAC-SHA256(secret, "gymUserId.window.E"), base64url (short enough for an easy-to-scan QR code);</item>
/// <item>accepted: the current window ±1 (phones' clocks drift), checked in constant time.</item>
/// </list>
/// The phone computes the same signature offline from the secret it received once (apps/mobile/src/checkin/code.ts);
/// both sides share a test vector.
/// </summary>
internal static class QrCodes
{
    public const int WindowSeconds = 30;
    private const int SignatureBytes = 16;

    public static long WindowAt(DateTimeOffset at) => at.ToUnixTimeSeconds() / WindowSeconds;

    public static byte[] Secret(byte[] masterKey, Guid gymUserId, int version) =>
        HMACSHA256.HashData(masterKey, Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{gymUserId:N}:{version}")));

    public static string Letter(CodePurpose purpose) => purpose == CodePurpose.Entry ? "E" : "T";

    public static string Signature(byte[] secret, Guid gymUserId, long window, CodePurpose purpose)
    {
        var message = Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{gymUserId:N}.{window}.{Letter(purpose)}"));
        return WebEncoders.Base64UrlEncode(HMACSHA256.HashData(secret, message).AsSpan(0, SignatureBytes));
    }

    public static string Code(byte[] secret, int version, Guid gymUserId, long window, CodePurpose purpose) =>
        string.Create(CultureInfo.InvariantCulture, $"{version}.{gymUserId:N}.{window}.{Letter(purpose)}.{Signature(secret, gymUserId, window, purpose)}");

    /// <summary>The parts of a code, or null for anything that isn't one (another QR code, a typo).</summary>
    public static ParsedCode? Parse(string? code)
    {
        var parts = code?.Trim().Split('.');
        if (parts is not { Length: 5 }
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var version)
            || !Guid.TryParseExact(parts[1], "N", out var gymUserId)
            || !long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var window)
            || parts[3] is not ("E" or "T")
            || parts[4].Length is 0 or > 40)
        {
            return null;
        }

        return new ParsedCode(version, gymUserId, window, parts[3] == "E" ? CodePurpose.Entry : CodePurpose.TimeClock, parts[4]);
    }

    /// <summary>Whether the code's window is the current one or a neighbour (clock drift up to about 30 s either way).</summary>
    public static bool IsFresh(ParsedCode code, DateTimeOffset now) => Math.Abs(code.Window - WindowAt(now)) <= 1;

    /// <summary>The signature matches the one derived for this person, version and window (constant-time comparison).</summary>
    public static bool HasValidSignature(ParsedCode code, byte[] masterKey)
    {
        var expected = Signature(Secret(masterKey, code.GymUserId, code.Version), code.GymUserId, code.Window, code.Purpose);
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(code.Signature));
    }
}
