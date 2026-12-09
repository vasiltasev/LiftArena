using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

namespace LiftArena.Tenancy.Features.Staff;

/// <summary>What a valid invitation token names.</summary>
internal sealed record InvitationTokenPayload(Guid GymId, Guid InvitationId, int TokenVersion);

/// <summary>
/// Invitation links (#26). The token is an ASP.NET Data Protection token (encrypted and signed with the keys kept in the
/// database, the same mechanism as the email confirmation links) that names the gym, the invitation and its version,
/// and expires with it. Nothing secret is stored: a stolen database row gives no usable link, and an email retried
/// by the outbox gets another token that is just as valid. Resend / cancel bump the version, which invalidates every
/// earlier token.
/// </summary>
internal sealed class InvitationTokens(IDataProtectionProvider provider)
{
    private readonly ITimeLimitedDataProtector _protector =
        provider.CreateProtector("LiftArena.Tenancy.StaffInvitation.v1").ToTimeLimitedDataProtector();

    public string Create(InvitationTokenPayload payload, DateTimeOffset expiresAt)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var plain = string.Create(CultureInfo.InvariantCulture, $"{payload.GymId:N}|{payload.InvitationId:N}|{payload.TokenVersion}");
        var bytes = _protector.Protect(System.Text.Encoding.UTF8.GetBytes(plain), expiresAt);
        return WebEncoders.Base64UrlEncode(bytes);
    }

    /// <summary>The payload, or null for anything forged, tampered with, expired or unreadable.</summary>
    public InvitationTokenPayload? Read(string token)
    {
        try
        {
            var plain = System.Text.Encoding.UTF8.GetString(_protector.Unprotect(WebEncoders.Base64UrlDecode(token), out _));
            var parts = plain.Split('|');
            return parts.Length == 3
                && Guid.TryParseExact(parts[0], "N", out var gymId)
                && Guid.TryParseExact(parts[1], "N", out var invitationId)
                && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var version)
                ? new InvitationTokenPayload(gymId, invitationId, version)
                : null;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
