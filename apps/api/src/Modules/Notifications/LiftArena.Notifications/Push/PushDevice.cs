using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Notifications.Push;

/// <summary>
/// A phone that may receive push messages for a person (#168, CLAUDE.md Module 5 "PushDevice"): its Expo push token.
/// Belongs to the person (one app for all gyms). Disabled when Expo reports the token dead or the person signs out.
/// </summary>
internal sealed class PushDevice : Entity, INotTenantScoped
{
    private PushDevice(Guid userId, string token, string platform)
    {
        UserId = userId;
        Token = token;
        Platform = platform;
    }

    public Guid UserId { get; private set; }

    public string Token { get; private set; }

    public string Platform { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    public DateTimeOffset? DisabledAt { get; private set; }

    public static PushDevice Register(Guid userId, string token, string platform, DateTimeOffset now) => new(userId, token, platform) { LastSeenAt = now };

    /// <summary>The same phone signs in again (maybe as someone else): it moves to that person and is active again.</summary>
    public void Seen(Guid userId, string platform, DateTimeOffset now)
    {
        UserId = userId;
        Platform = platform;
        LastSeenAt = now;
        DisabledAt = null;
    }

    public void Disable(DateTimeOffset now) => DisabledAt ??= now;
}

/// <summary>Expo's answer to one message (a "ticket"): checked later for a receipt, which tells whether the token died.</summary>
internal sealed class PushTicket : Entity, INotTenantScoped
{
    private PushTicket(Guid deviceId, string ticketRef)
    {
        DeviceId = deviceId;
        TicketRef = ticketRef;
    }

    public Guid DeviceId { get; private set; }

    public string TicketRef { get; private set; }

    public DateTimeOffset? CheckedAt { get; private set; }

    public static PushTicket For(Guid deviceId, string ticketRef) => new(deviceId, ticketRef);

    public void Checked(DateTimeOffset at) => CheckedAt = at;
}
