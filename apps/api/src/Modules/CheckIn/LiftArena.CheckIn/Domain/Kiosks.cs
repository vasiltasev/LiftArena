using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.AspNetCore.WebUtilities;

namespace LiftArena.CheckIn.Domain;

/// <summary>
/// A self-service tablet at a location (#42), optionally tied to one service (e.g. the sauna door). No staff login: it
/// proves itself with a device token whose secret is stored only as a SHA-256 hash. Revoking it stops it at once.
/// </summary>
internal sealed class CheckInDevice : Entity, ITenantScoped
{
    private CheckInDevice(Guid gymId, Guid locationId, Guid? serviceId, string name)
    {
        GymId = gymId;
        LocationId = locationId;
        ServiceId = serviceId;
        Name = name;
    }

    public Guid GymId { get; private set; }

    public Guid LocationId { get; private set; }

    public Guid? ServiceId { get; private set; }

    public string Name { get; private set; }

    /// <summary>SHA-256 of the token's secret part (hex); null until paired and after revoking.</summary>
    public string? TokenHash { get; private set; }

    public DateTimeOffset? PairedAt { get; private set; }

    public DateTimeOffset? LastSeenAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public static CheckInDevice Register(Guid gymId, Guid locationId, Guid? serviceId, string name) => new(gymId, locationId, serviceId, name.Trim());

    /// <summary>Returns the full token to hand to the tablet once; only its hash is kept.</summary>
    public string Pair(DateTimeOffset at)
    {
        var secret = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        TokenHash = Hash(secret);
        PairedAt = at;
        return string.Create(CultureInfo.InvariantCulture, $"{GymId:N}.{Id:N}.{secret}");
    }

    public void Seen(DateTimeOffset at) => LastSeenAt = at;

    public void Revoke(DateTimeOffset at)
    {
        RevokedAt = at;
        TokenHash = null;
    }

    public bool Accepts(string secret) =>
        RevokedAt is null && TokenHash is not null
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(TokenHash), Encoding.ASCII.GetBytes(Hash(secret)));

    internal static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>Splits "gymId.deviceId.secret"; the gym is read first so row-level security applies to the lookup.</summary>
    public static (Guid GymId, Guid DeviceId, string Secret)? ParseToken(string? token)
    {
        var parts = token?.Split('.');
        return parts is { Length: 3 } && Guid.TryParseExact(parts[0], "N", out var gym) && Guid.TryParseExact(parts[1], "N", out var device) && parts[2].Length is > 20 and < 100
            ? (gym, device, parts[2])
            : null;
    }
}

/// <summary>
/// A 6-digit code typed on the tablet to pair it (#42), valid 10 minutes, used once. Looked up before any gym is known,
/// so it isn't tenant-scoped (like an invitation link): it holds only a hash and which device it pairs. Guessing is
/// limited by the kiosk-pair rate limit (5 a minute per IP) and the short lifetime.
/// </summary>
internal sealed class KioskPairingCode : Audited, INotTenantScoped
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private KioskPairingCode(string codeHash, Guid deviceId, Guid deviceGymId, DateTimeOffset expiresAt)
    {
        CodeHash = codeHash;
        DeviceId = deviceId;
        DeviceGymId = deviceGymId;
        ExpiresAt = expiresAt;
    }

    public string CodeHash { get; private set; }

    public Guid DeviceId { get; private set; }

    /// <summary>Which gym to select before touching the device (not named gym_id: this table has no tenant policy).</summary>
    public Guid DeviceGymId { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public static (KioskPairingCode Row, string Code) Create(CheckInDevice device, DateTimeOffset now)
    {
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        return (new KioskPairingCode(CheckInDevice.Hash(code), device.Id, device.GymId, now + Lifetime), code);
    }
}
