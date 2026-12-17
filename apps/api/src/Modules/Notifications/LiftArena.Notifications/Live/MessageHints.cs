using LiftArena.Messaging.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.SignalR;

namespace LiftArena.Notifications.Live;

/// <summary>
/// Live hints for messaging (#185): to the member's and the staff member's personal groups, and for conversations with the
/// gym to the gym's inbox group (the desk screens watching it). Every person in a conversation is in one of those groups,
/// so no group per conversation is needed. Hints carry only the conversation ID; the apps refetch.
/// </summary>
internal sealed class MessageHints(IHubContext<LiveHub> hub, ITenancyApi tenancy) : IDomainEventHandler<MessageSent>, IDomainEventHandler<MessagesRead>
{
    public Task HandleAsync(MessageSent e, CancellationToken ct) => SendAsync("MessageReceived", e.GymId, e.ConversationId, e.MemberGymUserId, e.StaffGymUserId, ct);

    public Task HandleAsync(MessagesRead e, CancellationToken ct) => SendAsync("MessageRead", e.GymId, e.ConversationId, e.MemberGymUserId, e.StaffGymUserId, ct);

    private async Task SendAsync(string hint, Guid gymId, Guid conversationId, Guid member, Guid? staff, CancellationToken ct)
    {
        var people = await tenancy.GetGymUsersAsync(gymId, [.. new[] { (Guid?)member, staff }.OfType<Guid>()], ct);
        foreach (var person in people)
        {
            await hub.Clients.Group(LiveHub.User(person.UserId)).SendAsync(hint, new { conversationId }, ct);
        }

        if (staff is null)
        {
            await hub.Clients.Group(LiveHub.Inbox(gymId)).SendAsync(hint, new { conversationId }, ct);
        }
    }
}
