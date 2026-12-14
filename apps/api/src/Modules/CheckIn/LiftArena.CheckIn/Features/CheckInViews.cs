using LiftArena.CheckIn.Domain;
using LiftArena.Identity.Contracts;
using LiftArena.Tenancy.Contracts;

namespace LiftArena.CheckIn.Features;

internal sealed record CheckInPerson(Guid GymUserId, string FirstName, string LastName, Uri? PhotoUrl);

/// <param name="Person">Null for a code that isn't this gym's (nothing is revealed about who it claims to be).</param>
internal sealed record CheckInResponse(
    Guid Id, Guid LocationId, DateTimeOffset CheckedInAt, CheckInMethod Method, CheckInResult Result, DenialReason? DenialReason,
    bool IsReentry, bool InGracePeriod, CheckInPerson? Person, Guid? ServiceId = null, int? RemainingAfter = null, TimeClockAction? TimeClock = null);

/// <summary>Turns check-ins into responses with the person's name (and photo for a single scan: the desk compares faces).</summary>
internal static class CheckInViews
{
    public static async Task<CheckInResponse> OneAsync(
        CheckInRecord record, ITenancyApi tenancy, IIdentityApi identity, CancellationToken cancellationToken)
    {
        CheckInPerson? person = null;
        if (record.GymUserId is { } gymUserId
            && await tenancy.GetGymUserAsync(record.GymId, gymUserId, cancellationToken) is { } gymUser
            && await identity.GetProfileAsync(gymUser.UserId, cancellationToken) is { } profile)
        {
            person = new CheckInPerson(gymUserId, profile.FirstName, profile.LastName, profile.PhotoUrl);
        }

        return From(record, person);
    }

    /// <summary>A scan's answer: a check-in, or a staff time clock scan (#131) in the same shape (TimeClock set).</summary>
    public static async Task<CheckInResponse> ScanAsync(Guid gymId, ScanResult scan, ITenancyApi tenancy, IIdentityApi identity, CancellationToken cancellationToken)
    {
        if (scan.CheckIn is { } record)
        {
            return await OneAsync(record, tenancy, identity, cancellationToken);
        }

        var c = scan.Clock!;
        CheckInPerson? person = null;
        if (await tenancy.GetGymUserAsync(gymId, c.GymUserId, cancellationToken) is { } gymUser && await identity.GetProfileAsync(gymUser.UserId, cancellationToken) is { } profile)
        {
            person = new CheckInPerson(c.GymUserId, profile.FirstName, profile.LastName, profile.PhotoUrl);
        }

        return new CheckInResponse(
            c.EntryId ?? Guid.CreateVersion7(), c.LocationId, c.At, c.Method, c.Denial is null ? CheckInResult.Allowed : CheckInResult.Denied, c.Denial,
            false, false, person, null, null, c.Action);
    }

    /// <summary>Names without photos (a feed of many rows would need one signed photo link each).</summary>
    public static async Task<IReadOnlyList<CheckInResponse>> ManyAsync(
        Guid gymId, IReadOnlyList<CheckInRecord> records, ITenancyApi tenancy, IIdentityApi identity, CancellationToken cancellationToken)
    {
        var gymUserIds = records.Where(r => r.GymUserId.HasValue).Select(r => r.GymUserId!.Value).Distinct().ToList();
        var gymUsers = await tenancy.GetGymUsersAsync(gymId, gymUserIds, cancellationToken);
        var contacts = (await identity.GetContactsAsync(gymUsers.Select(g => g.UserId).ToList(), cancellationToken)).ToDictionary(c => c.UserId);
        var people = gymUsers
            .Where(g => contacts.ContainsKey(g.UserId))
            .ToDictionary(g => g.Id, g => new CheckInPerson(g.Id, contacts[g.UserId].FirstName, contacts[g.UserId].LastName, null));
        return records.Select(r => From(r, r.GymUserId is { } id ? people.GetValueOrDefault(id) : null)).ToList();
    }

    private static CheckInResponse From(CheckInRecord r, CheckInPerson? person) =>
        new(r.Id, r.LocationId, r.CheckedInAt, r.Method, r.Result, r.DenialReason, r.IsReentry, r.InGracePeriod, person, r.ServiceId, r.RemainingAfter);
}
