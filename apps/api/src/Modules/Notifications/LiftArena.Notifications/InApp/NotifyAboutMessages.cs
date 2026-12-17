using LiftArena.Messaging.Contracts;
using LiftArena.Notifications.Domain;
using LiftArena.SharedKernel.Messaging;
using LiftArena.Tenancy.Contracts;

namespace LiftArena.Notifications.InApp;

/// <summary>
/// A new message (#185) notifies the other side: the member, or the trainer / specialist they wrote to (push; can be
/// turned off; held during quiet hours). Messages to the gym's shared inbox notify nobody: the desk sees the inbox live.
/// </summary>
internal sealed class NotifyAboutMessages(NotificationWriter writer, ITenancyApi tenancy) : IDomainEventHandler<MessageSent>
{
    public async Task HandleAsync(MessageSent e, CancellationToken ct)
    {
        Guid to;
        string from;
        if (e.FromMember)
        {
            if (e.StaffGymUserId is not { } staff)
            {
                return;
            }

            (to, from) = (staff, await writer.NameAsync(e.GymId, e.MemberGymUserId, ct));
        }
        else
        {
            to = e.MemberGymUserId;
            from = e.StaffGymUserId is { } staff ? await writer.NameAsync(e.GymId, staff, ct) : (await tenancy.GetGymByIdAsync(e.GymId, ct))?.Name ?? "";
        }

        var values = new Dictionary<string, string> { ["person"] = from, ["text"] = e.Preview };
        await writer.NotifyAsync(e.GymId, to, "message_received", NotificationCategory.Messages, $"message:{e.MessageId}", values, $"messages/{e.ConversationId}", ct);
    }
}
