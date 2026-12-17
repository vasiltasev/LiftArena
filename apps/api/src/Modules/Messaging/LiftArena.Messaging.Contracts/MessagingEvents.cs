using LiftArena.SharedKernel.Domain;

namespace LiftArena.Messaging.Contracts;

/// <summary>
/// A message was sent (#185). Notifications tells the other side (push, can be turned off) and sends the live hint.
/// <paramref name="StaffGymUserId"/> is null for a conversation with the gym's shared inbox.
/// </summary>
/// <param name="FromMember">True when the member wrote it, false when the gym or the staff member did.</param>
/// <param name="Preview">The start of the text, for the notification.</param>
[EventName("messaging.message_sent")]
public sealed record MessageSent(
    Guid GymId, Guid ConversationId, Guid MessageId, Guid MemberGymUserId, Guid? StaffGymUserId, Guid SenderGymUserId, bool FromMember, string Preview,
    DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>One side read the conversation (#185): the other side's screen can show "Seen".</summary>
[EventName("messaging.messages_read")]
public sealed record MessagesRead(Guid GymId, Guid ConversationId, Guid MemberGymUserId, Guid? StaffGymUserId, bool ByMember, DateTimeOffset OccurredAt) : IDomainEvent;
