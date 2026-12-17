using LiftArena.Messaging.Contracts;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Messaging.Domain;

/// <summary>MemberGym: a member and the gym's shared inbox (answered by the desk). MemberStaff: a member and one trainer or specialist.</summary>
internal enum ConversationType
{
    MemberGym,
    MemberStaff,
}

/// <summary>
/// A conversation always has exactly two sides (#185): the member, and either the gym's shared inbox or one staff member.
/// So each side's "read up to" lives on the conversation itself instead of a participants table (the ERD's
/// ConversationParticipant), and a block or a report is a mark on the conversation. One conversation per member and side.
/// </summary>
internal sealed class Conversation : Entity, ITenantScoped
{
    public const int PreviewLength = 120;

    private Conversation(Guid gymId, ConversationType type, Guid memberGymUserId, Guid? staffGymUserId)
    {
        GymId = gymId;
        Type = type;
        MemberGymUserId = memberGymUserId;
        StaffGymUserId = staffGymUserId;
    }

    public Guid GymId { get; private set; }

    public ConversationType Type { get; private set; }

    public Guid MemberGymUserId { get; private set; }

    /// <summary>The trainer or specialist; null for the gym's shared inbox.</summary>
    public Guid? StaffGymUserId { get; private set; }

    public DateTimeOffset? MemberLastReadAt { get; private set; }

    /// <summary>The staff member, or for the shared inbox whoever at the desk read it last.</summary>
    public DateTimeOffset? StaffLastReadAt { get; private set; }

    public DateTimeOffset? LastMessageAt { get; private set; }

    public string? LastMessagePreview { get; private set; }

    /// <summary>The gym side stopped the member from writing here (abuse); the staff side can still write.</summary>
    public DateTimeOffset? BlockedAt { get; private set; }

    public Guid? BlockedByGymUserId { get; private set; }

    /// <summary>Reported to the managers, who can then read it.</summary>
    public DateTimeOffset? ReportedAt { get; private set; }

    public Guid? ReportedByGymUserId { get; private set; }

    public string? ReportReason { get; private set; }

    public static Conversation WithGym(Guid gymId, Guid memberGymUserId) => new(gymId, ConversationType.MemberGym, memberGymUserId, null);

    public static Conversation WithStaff(Guid gymId, Guid memberGymUserId, Guid staffGymUserId) =>
        new(gymId, ConversationType.MemberStaff, memberGymUserId, staffGymUserId);

    public Message Send(Guid senderGymUserId, Guid senderUserId, bool fromMember, string body, DateTimeOffset now)
    {
        var message = new Message(GymId, Id, senderGymUserId, senderUserId, fromMember, body.Trim());
        LastMessageAt = now;
        LastMessagePreview = Preview(message.Body);
        Read(fromMember, now); // writing means having read what came before
        Raise(new MessageSent(GymId, Id, message.Id, MemberGymUserId, StaffGymUserId, senderGymUserId, fromMember, LastMessagePreview, now));
        return message;
    }

    public void Read(bool byMember, DateTimeOffset now)
    {
        if (byMember)
        {
            MemberLastReadAt = now;
        }
        else
        {
            StaffLastReadAt = now;
        }
    }

    public void MarkRead(bool byMember, DateTimeOffset now)
    {
        Read(byMember, now);
        Raise(new MessagesRead(GymId, Id, MemberGymUserId, StaffGymUserId, byMember, now));
    }

    public void Block(Guid by, DateTimeOffset now)
    {
        BlockedAt ??= now;
        BlockedByGymUserId ??= by;
    }

    public void Unblock()
    {
        BlockedAt = null;
        BlockedByGymUserId = null;
    }

    public void Report(Guid by, string reason, DateTimeOffset now)
    {
        ReportedAt = now;
        ReportedByGymUserId = by;
        ReportReason = reason.Trim();
    }

    public static string Preview(string body) => body.Length <= PreviewLength ? body : body[..PreviewLength] + "…";
}

/// <summary>One message. Text only for now (images later). Edits and deletions are marked, the row stays.</summary>
internal sealed class Message : Entity, ITenantScoped
{
    public const int MaxLength = 2000;

    internal Message(Guid gymId, Guid conversationId, Guid senderGymUserId, Guid senderUserId, bool fromMember, string body)
    {
        GymId = gymId;
        ConversationId = conversationId;
        SenderGymUserId = senderGymUserId;
        SenderUserId = senderUserId;
        FromMember = fromMember;
        Body = body;
    }

    public Guid GymId { get; private set; }

    public Guid ConversationId { get; private set; }

    public Guid SenderGymUserId { get; private set; }

    /// <summary>Kept so a deleted account's messages can be found and emptied.</summary>
    public Guid SenderUserId { get; private set; }

    public bool FromMember { get; private set; }

    public string Body { get; private set; }

    public DateTimeOffset? EditedAt { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public void Edit(string body, DateTimeOffset now)
    {
        Body = body.Trim();
        EditedAt = now;
    }

    /// <summary>The text is removed; "message deleted" stays in place so the conversation still makes sense.</summary>
    public void Delete(DateTimeOffset now)
    {
        Body = "";
        DeletedAt ??= now;
    }
}

internal static class MessagingErrors
{
    public static readonly Error ConversationNotFound = Error.NotFound("messaging.conversation_not_found", "No such conversation.");

    public static readonly Error MessageNotFound = Error.NotFound("messaging.message_not_found", "No such message of yours.");

    /// <summary>The person to write to isn't a trainer or specialist here, or (staff writing first) isn't their assigned member.</summary>
    public static readonly Error CantWriteTo = Error.Forbidden("messaging.cant_write_to", "You can't start a conversation with this person.");

    public static readonly Error Blocked = Error.Conflict("messaging.blocked", "The gym has closed this conversation.");
}
