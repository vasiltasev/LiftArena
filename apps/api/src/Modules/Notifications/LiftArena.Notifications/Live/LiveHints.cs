using LiftArena.CheckIn.Contracts;
using LiftArena.Scheduling.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.SignalR;

namespace LiftArena.Notifications.Live;

/// <summary>
/// Outbox handlers that tell open screens something changed (#169): published after the change is saved, never from
/// inside the request. Hints only: names of what changed, no personal data; the apps refetch.
/// </summary>
internal sealed class LiveHints(IHubContext<LiveHub> hub, ITenancyApi tenancy, ITenantContext tenant)
    : IDomainEventHandler<CheckedIn>, IDomainEventHandler<ClassBooked>, IDomainEventHandler<BookingCancelled>, IDomainEventHandler<WaitlistPromoted>,
      IDomainEventHandler<ClassCancelled>, IDomainEventHandler<SpotOpenToClaim>, IDomainEventHandler<AppointmentRequested>,
      IDomainEventHandler<AppointmentConfirmed>, IDomainEventHandler<AppointmentDeclined>, IDomainEventHandler<AppointmentExpired>,
      IDomainEventHandler<AppointmentCancelled>
{
    public async Task HandleAsync(CheckedIn e, CancellationToken ct)
    {
        await hub.Clients.Group(LiveHub.FrontDesk(e.LocationId)).SendAsync("CheckInRecorded", new { e.LocationId }, ct);
        await hub.Clients.Group(LiveHub.Occupancy(e.LocationId)).SendAsync("OccupancyChanged", new { e.LocationId }, ct);
    }

    public Task HandleAsync(ClassBooked e, CancellationToken ct) => SpotsAsync(e.ClassSessionId, [e.GymUserId], ct);

    public Task HandleAsync(BookingCancelled e, CancellationToken ct) => SpotsAsync(e.ClassSessionId, [e.GymUserId], ct);

    public Task HandleAsync(WaitlistPromoted e, CancellationToken ct) => SpotsAsync(e.ClassSessionId, [e.GymUserId], ct);

    public Task HandleAsync(ClassCancelled e, CancellationToken ct) => SpotsAsync(e.ClassSessionId, e.BookedGymUserIds, ct);

    public Task HandleAsync(SpotOpenToClaim e, CancellationToken ct) => SpotsAsync(e.ClassSessionId, e.WaitingGymUserIds, ct);

    public Task HandleAsync(AppointmentRequested e, CancellationToken ct) => AppointmentAsync(e.AppointmentId, e.MemberGymUserId, e.ProviderGymUserId, ct);

    public Task HandleAsync(AppointmentConfirmed e, CancellationToken ct) => AppointmentAsync(e.AppointmentId, e.MemberGymUserId, e.ProviderGymUserId, ct);

    public Task HandleAsync(AppointmentDeclined e, CancellationToken ct) => AppointmentAsync(e.AppointmentId, e.MemberGymUserId, e.ProviderGymUserId, ct);

    public Task HandleAsync(AppointmentExpired e, CancellationToken ct) => AppointmentAsync(e.AppointmentId, e.MemberGymUserId, e.ProviderGymUserId, ct);

    public Task HandleAsync(AppointmentCancelled e, CancellationToken ct) => AppointmentAsync(e.AppointmentId, e.MemberGymUserId, e.ProviderGymUserId, ct);

    private async Task SpotsAsync(Guid sessionId, IReadOnlyCollection<Guid> people, CancellationToken ct)
    {
        await hub.Clients.Group(LiveHub.Session(sessionId)).SendAsync("SpotsChanged", new { sessionId }, ct);
        foreach (var userId in await UsersAsync(people, ct))
        {
            await hub.Clients.Group(LiveHub.User(userId)).SendAsync("BookingUpdated", new { sessionId }, ct);
        }
    }

    private async Task AppointmentAsync(Guid appointmentId, Guid member, Guid provider, CancellationToken ct)
    {
        foreach (var userId in await UsersAsync([member, provider], ct))
        {
            await hub.Clients.Group(LiveHub.User(userId)).SendAsync("AppointmentUpdated", new { appointmentId }, ct);
        }
    }

    private async Task<IEnumerable<Guid>> UsersAsync(IReadOnlyCollection<Guid> gymUserIds, CancellationToken ct) =>
        (await tenancy.GetGymUsersAsync(tenant.GymId!.Value, gymUserIds, ct)).Select(p => p.UserId);
}
