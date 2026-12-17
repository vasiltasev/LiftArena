using System.Security.Claims;
using LiftArena.CheckIn.Contracts;
using LiftArena.Scheduling.Contracts;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.SignalR;

namespace LiftArena.Notifications.Live;

/// <summary>
/// The one real-time hub, <c>/hubs/live</c> (#169, CLAUDE.md Module 5 "Real-time"). Messages are hints ("something
/// changed"): the apps refetch from the REST API, which stays the truth. A signed-in person joins their personal group
/// automatically; everything else is a join the server checks: a class at a gym they belong to, a location's occupancy
/// (members only when the gym shows it), a location's front desk feed (staff who work there, or that location's kiosk,
/// which connects with its device token). One instance, in memory; a Redis backplane only if scaled out.
/// </summary>
internal sealed class LiveHub(ITenancyApi tenancy, ISchedulingApi scheduling, ICheckInApi checkIn, TenantContext tenant) : Hub
{
    public static string User(Guid userId) => $"user:{userId}";

    public static string Session(Guid sessionId) => $"session:{sessionId}";

    public static string Occupancy(Guid locationId) => $"occupancy:{locationId}";

    public static string FrontDesk(Guid locationId) => $"frontdesk:{locationId}";

    /// <summary>The gym's shared message inbox (#185): desk staff, Managers and Owners.</summary>
    public static string Inbox(Guid gymId) => $"inbox:{gymId}";

    public override async Task OnConnectedAsync()
    {
        if (UserId is { } userId)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, User(userId));
        }
        else if (Context.GetHttpContext()?.Request.Query["kiosk_token"].ToString() is { Length: > 0 } token
            && await checkIn.ValidateKioskTokenAsync(token, Context.ConnectionAborted) is { } kiosk)
        {
            Context.Items["kiosk"] = kiosk; // a kiosk may watch only its own location's front desk
        }
        else
        {
            Context.Abort(); // neither a person nor a kiosk
        }

        await base.OnConnectedAsync();
    }

    public async Task<bool> WatchSession(Guid gymId, Guid sessionId)
    {
        if (await MemberAsync(gymId) is null)
        {
            return false;
        }

        tenant.SelectGym(gymId);
        if (await scheduling.GetActivityAsync(sessionId, Context.ConnectionAborted) is null)
        {
            return false; // not a class at this gym
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, Session(sessionId));
        return true;
    }

    public Task UnwatchSession(Guid sessionId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, Session(sessionId));

    public async Task<bool> WatchOccupancy(Guid gymId, Guid locationId)
    {
        if (await MemberAsync(gymId) is not { } person || !await WorksOrMayWatchAsync(gymId, person, locationId))
        {
            return false;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, Occupancy(locationId));
        return true;
    }

    public Task UnwatchOccupancy(Guid locationId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, Occupancy(locationId));

    public async Task<bool> WatchFrontDesk(Guid gymId, Guid locationId)
    {
        var allowed = Context.Items.TryGetValue("kiosk", out var item) && item is KioskIdentity kiosk
            ? kiosk.GymId == gymId && kiosk.LocationId == locationId
            : await MemberAsync(gymId) is { } person && await StaffAtAsync(gymId, person, locationId);
        if (!allowed)
        {
            return false;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, FrontDesk(locationId));
        return true;
    }

    public Task UnwatchFrontDesk(Guid locationId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, FrontDesk(locationId));

    public async Task<bool> WatchInbox(Guid gymId)
    {
        if (await MemberAsync(gymId) is not { } person || !person.Roles.Any(r => r is "Owner" or "Manager" or "FrontDesk"))
        {
            return false;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, Inbox(gymId));
        return true;
    }

    public Task UnwatchInbox(Guid gymId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, Inbox(gymId));

    private Guid? UserId => Guid.TryParse(Context.User?.FindFirstValue("sub"), out var id) ? id : null;

    /// <summary>The caller's active place at the gym, or null (someone from another gym can't join its groups).</summary>
    private async Task<GymUserSummary?> MemberAsync(Guid gymId) =>
        UserId is { } userId && await tenancy.FindGymUserAsync(gymId, userId, Context.ConnectionAborted) is { Status: "Active" } person ? person : null;

    private async Task<bool> StaffAtAsync(Guid gymId, GymUserSummary person, Guid locationId) =>
        person.Roles.Any(r => r is "Owner" or "Manager" or "FrontDesk")
        && (await tenancy.GetStaffLocationIdsAsync(gymId, person.Id, Context.ConnectionAborted))?.Contains(locationId) == true;

    private async Task<bool> WorksOrMayWatchAsync(Guid gymId, GymUserSummary person, Guid locationId) =>
        await StaffAtAsync(gymId, person, locationId) || await tenancy.ShowsOccupancyToMembersAsync(gymId, Context.ConnectionAborted);
}
