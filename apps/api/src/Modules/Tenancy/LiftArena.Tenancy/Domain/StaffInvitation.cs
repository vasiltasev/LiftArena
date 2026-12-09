using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Tenancy.Domain;

/// <summary>
/// An invitation to join a gym's staff (#26, flow 2): one email, one role, the locations the person will work at.
/// The link's token is not stored: it is a signed, encrypted Data Protection token naming this invitation and its
/// <see cref="TokenVersion"/> (see InvitationTokens). Resending or cancelling bumps the version, so older links stop
/// working; accepting sets <see cref="AcceptedAt"/>, so a link works once.
/// </summary>
internal sealed class StaffInvitation : Entity, ITenantScoped
{
    public static readonly TimeSpan ValidFor = TimeSpan.FromDays(7);

    /// <summary>Roles that can be invited. Members sign up themselves; Owners can only be invited by an Owner.</summary>
    public static readonly IReadOnlySet<GymRole> StaffRoles =
        new HashSet<GymRole> { GymRole.Owner, GymRole.Manager, GymRole.FrontDesk, GymRole.Trainer, GymRole.Specialist };

    private readonly List<StaffInvitationLocation> _locations = [];

    private StaffInvitation(Guid gymId, string email, GymRole role, Guid invitedByGymUserId)
    {
        GymId = gymId;
        Email = email;
        Role = role;
        InvitedByGymUserId = invitedByGymUserId;
    }

    public Guid GymId { get; private set; }

    /// <summary>Stored lower-case and trimmed, so "Marko@Gym.mk" and "marko@gym.mk" are one invitation.</summary>
    public string Email { get; private set; }

    public GymRole Role { get; private set; }

    public Guid InvitedByGymUserId { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    /// <summary>Part of the signed token; bumped on resend and cancel, which makes every earlier link invalid.</summary>
    public int TokenVersion { get; private set; }

    public DateTimeOffset? AcceptedAt { get; private set; }

    public Guid? AcceptedByUserId { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public IReadOnlyCollection<StaffInvitationLocation> Locations => _locations.AsReadOnly();

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    public static StaffInvitation Create(
        Guid gymId, string email, GymRole role, IEnumerable<Guid> locationIds, Guid invitedByGymUserId, DateTimeOffset now)
    {
        var invitation = new StaffInvitation(gymId, NormalizeEmail(email), role, invitedByGymUserId);
        if (role != GymRole.Owner) // Owners act at every location
        {
            foreach (var locationId in locationIds.Distinct())
            {
                invitation._locations.Add(new StaffInvitationLocation(invitation.Id, gymId, locationId));
            }
        }

        invitation.Send(now);
        return invitation;
    }

    public bool IsOpen(DateTimeOffset now) => AcceptedAt is null && CancelledAt is null && ExpiresAt > now;

    /// <summary>(Re)sends the email with a fresh link, valid for another 7 days; earlier links stop working.</summary>
    public void Send(DateTimeOffset now)
    {
        TokenVersion++;
        ExpiresAt = now + ValidFor;
        Raise(new StaffInvited(Id, GymId, TokenVersion, now));
    }

    public void Cancel(DateTimeOffset now)
    {
        CancelledAt = now;
        TokenVersion++; // the link in the inbox stops working at once
    }

    public void Accept(Guid userId, DateTimeOffset now)
    {
        AcceptedAt = now;
        AcceptedByUserId = userId;
    }
}

/// <summary>A location the invited person will work at. Carries GymId, like every tenant child table (one RLS policy).</summary>
internal sealed class StaffInvitationLocation : Audited, ITenantScoped
{
    public StaffInvitationLocation(Guid invitationId, Guid gymId, Guid locationId)
    {
        InvitationId = invitationId;
        GymId = gymId;
        LocationId = locationId;
    }

    public Guid InvitationId { get; private set; }

    public Guid GymId { get; private set; }

    public Guid LocationId { get; private set; }
}

/// <summary>Internal: Tenancy's own handler creates the link and sends the email (the token never enters the outbox).</summary>
[EventName("tenancy.staff_invited")]
internal sealed record StaffInvited(Guid InvitationId, Guid GymId, int TokenVersion, DateTimeOffset OccurredAt) : IDomainEvent;
