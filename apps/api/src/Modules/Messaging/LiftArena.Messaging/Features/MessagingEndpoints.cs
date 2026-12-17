using FluentValidation;
using LiftArena.Billing.Contracts;
using LiftArena.Identity.Contracts;
using LiftArena.Messaging.Domain;
using LiftArena.Messaging.Persistence;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LiftArena.Messaging.Features;

/// <param name="StaffGymUserId">A member writing to a trainer or specialist; empty = to the gym (reception).</param>
/// <param name="MemberGymUserId">A trainer writing first to one of their assigned members.</param>
internal sealed record StartConversationRequest(Guid? StaffGymUserId, Guid? MemberGymUserId);

internal sealed record SendMessageRequest(string Body);

internal sealed record ReportConversationRequest(string Reason);

internal sealed record PersonRef(Guid GymUserId, string Name);

/// <param name="Role">"Trainer" or "Specialist".</param>
internal sealed record ContactResponse(Guid GymUserId, string Name, string Role);

/// <param name="Staff">The trainer or specialist; null when the other side is the gym's shared inbox.</param>
/// <param name="Unread">Messages from the other side the caller's side hasn't read.</param>
internal sealed record ConversationResponse(
    Guid Id, string Type, PersonRef Member, PersonRef? Staff, DateTimeOffset? LastMessageAt, string? LastMessagePreview, int Unread, bool Blocked,
    bool Reported, string? ReportReason);

/// <param name="Body">Empty when deleted.</param>
/// <param name="Mine">Sent by the caller (they may edit or delete it).</param>
internal sealed record MessageResponse(
    Guid Id, Guid SenderGymUserId, string SenderName, bool FromMember, string Body, DateTimeOffset SentAt, DateTimeOffset? EditedAt, bool Deleted, bool Mine);

/// <param name="OtherSideReadAt">Up to when the other side has read ("Seen" under my messages before it).</param>
internal sealed record MessagePage(IReadOnlyList<MessageResponse> Items, Guid? NextCursor, DateTimeOffset? OtherSideReadAt);

internal sealed class SendMessageValidator : AbstractValidator<SendMessageRequest>
{
    public SendMessageValidator() =>
        RuleFor(r => r.Body).Must(b => !string.IsNullOrWhiteSpace(b)).WithErrorCode("common.required")
            .MaximumLength(Message.MaxLength).WithErrorCode("common.too_long");
}

internal sealed class ReportConversationValidator : AbstractValidator<ReportConversationRequest>
{
    public ReportConversationValidator() =>
        RuleFor(r => r.Reason).Must(b => !string.IsNullOrWhiteSpace(b)).WithErrorCode("common.required").MaximumLength(500).WithErrorCode("common.too_long");
}

/// <summary>Which side of a conversation the caller is on. A moderator (a manager reading a reported one) only reads.</summary>
internal enum Side
{
    Member,
    Staff,
    Gym,
    Moderator,
}

/// <summary>
/// Messaging (#185), text only. A member writes to the gym (one shared inbox, answered by the desk) or to any trainer or
/// specialist; staff write first only to members assigned to them. The gym side can close a conversation for abuse;
/// either side can report it, and managers then read it.
/// </summary>
internal static class MessagingEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/conversations", MineAsync).WithName("GetMyConversations").WithTags("Messaging")
            .WithSummary("My conversations here, newest first, with unread counts").RequirePermission(Permissions.MessagesUse);
        gym.MapGet("/inbox", InboxAsync).WithName("GetGymInbox").WithTags("Messaging")
            .WithSummary("The gym's shared inbox: conversations members started with the gym").RequirePermission(Permissions.InboxAnswer);
        gym.MapGet("/conversations/reported", ReportedAsync).WithName("GetReportedConversations").WithTags("Messaging")
            .WithSummary("Conversations someone reported (managers)").RequirePermission(Permissions.MessagesModerate);
        gym.MapGet("/conversations/contacts", ContactsAsync).WithName("GetMessageContacts").WithTags("Messaging")
            .WithSummary("Trainers and specialists a member can write to (the gym itself is always possible)").RequirePermission(Permissions.MessagesUse);
        gym.MapPost("/conversations", StartAsync).WithName("StartConversation").WithTags("Messaging")
            .WithSummary("Open (or get) a conversation with the gym, a trainer / specialist, or one of my assigned members")
            .RequirePermission(Permissions.MessagesUse).ProducesProblem(StatusCodes.Status403Forbidden);
        gym.MapGet("/conversations/{id:guid}/messages", MessagesAsync).WithName("GetConversationMessages").WithTags("Messaging")
            .WithSummary("Messages, newest first (cursor)").RequirePermission(Permissions.MessagesUse).ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapPost("/conversations/{id:guid}/messages", SendAsync).WithName("SendMessage").WithTags("Messaging")
            .WithSummary("Send a message (Idempotency-Key)").RequirePermission(Permissions.MessagesUse).WithValidation<SendMessageRequest>()
            .WithIdempotency<MessagingDbContext>().ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        gym.MapPatch("/messages/{id:guid}", EditAsync).WithName("EditMessage").WithTags("Messaging")
            .WithSummary("Edit one of my messages").RequirePermission(Permissions.MessagesUse).WithValidation<SendMessageRequest>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapDelete("/messages/{id:guid}", DeleteAsync).WithName("DeleteMessage").WithTags("Messaging")
            .WithSummary("Delete one of my messages").RequirePermission(Permissions.MessagesUse).ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapPost("/conversations/{id:guid}/read", ReadAsync).WithName("ReadConversation").WithTags("Messaging")
            .WithSummary("Mark the conversation read for my side").RequirePermission(Permissions.MessagesUse).ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapPost("/conversations/{id:guid}/block", (Guid id, ITenantContext tenant, MessagingDbContext db, ITenancyApi tenancy, IIdentityApi identity, TimeProvider clock, CancellationToken ct) =>
                BlockAsync(id, true, tenant, db, tenancy, identity, clock, ct))
            .WithName("BlockConversation").WithTags("Messaging").WithSummary("Stop the member writing here (gym side)")
            .RequirePermission(Permissions.MessagesUse).ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapPost("/conversations/{id:guid}/unblock", (Guid id, ITenantContext tenant, MessagingDbContext db, ITenancyApi tenancy, IIdentityApi identity, TimeProvider clock, CancellationToken ct) =>
                BlockAsync(id, false, tenant, db, tenancy, identity, clock, ct))
            .WithName("UnblockConversation").WithTags("Messaging").WithSummary("Let the member write again")
            .RequirePermission(Permissions.MessagesUse).ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapPost("/conversations/{id:guid}/report", ReportAsync).WithName("ReportConversation").WithTags("Messaging")
            .WithSummary("Report a conversation to the managers").RequirePermission(Permissions.MessagesUse).WithValidation<ReportConversationRequest>()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    /// <summary>The caller's side, or null when the conversation isn't theirs to see (404, like another gym's data).</summary>
    internal static Side? SideOf(Conversation c, ITenantContext tenant) =>
        c.MemberGymUserId == tenant.GymUserId ? Side.Member
        : c.Type == ConversationType.MemberStaff && c.StaffGymUserId == tenant.GymUserId ? Side.Staff
        : c.Type == ConversationType.MemberGym && tenant.HasPermission(Permissions.InboxAnswer) ? Side.Gym
        : c.ReportedAt is not null && tenant.HasPermission(Permissions.MessagesModerate) ? Side.Moderator
        : null;

    private static async Task<Ok<List<ConversationResponse>>> MineAsync(
        ITenantContext tenant, MessagingDbContext db, ITenancyApi tenancy, IIdentityApi identity, CancellationToken cancellationToken)
    {
        var me = tenant.GymUserId!.Value;
        var rows = await db.Conversations.AsNoTracking()
            .Where(c => c.MemberGymUserId == me || (c.Type == ConversationType.MemberStaff && c.StaffGymUserId == me))
            .OrderByDescending(c => c.LastMessageAt).ToListAsync(cancellationToken);
        return TypedResults.Ok(await ResponsesAsync(rows, c => c.MemberGymUserId == me, tenant, db, tenancy, identity, cancellationToken));
    }

    private static async Task<Ok<List<ConversationResponse>>> InboxAsync(
        ITenantContext tenant, MessagingDbContext db, ITenancyApi tenancy, IIdentityApi identity, CancellationToken cancellationToken)
    {
        var rows = await db.Conversations.AsNoTracking().Where(c => c.Type == ConversationType.MemberGym && c.LastMessageAt != null)
            .OrderByDescending(c => c.LastMessageAt).Take(200).ToListAsync(cancellationToken);
        return TypedResults.Ok(await ResponsesAsync(rows, _ => false, tenant, db, tenancy, identity, cancellationToken));
    }

    private static async Task<Ok<List<ConversationResponse>>> ReportedAsync(
        ITenantContext tenant, MessagingDbContext db, ITenancyApi tenancy, IIdentityApi identity, CancellationToken cancellationToken)
    {
        var rows = await db.Conversations.AsNoTracking().Where(c => c.ReportedAt != null).OrderByDescending(c => c.ReportedAt).ToListAsync(cancellationToken);
        return TypedResults.Ok(await ResponsesAsync(rows, _ => false, tenant, db, tenancy, identity, cancellationToken));
    }

    private static async Task<Results<Ok<ConversationResponse>, ProblemHttpResult>> StartAsync(
        StartConversationRequest request, ITenantContext tenant, MessagingDbContext db, ITenancyApi tenancy, IIdentityApi identity, IBillingApi billing,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        var me = tenant.GymUserId!.Value;
        Guid member;
        Guid? staff;
        if (request.MemberGymUserId is { } toMember)
        {
            // Staff write first only to members assigned to them now (semi-personal or personal).
            if (await billing.GetTrainingWithAsync(me, toMember, clock.GetUtcNow(), cancellationToken) is null)
            {
                return MessagingErrors.CantWriteTo.ToProblem();
            }

            (member, staff) = (toMember, me);
        }
        else
        {
            if (!tenant.HasAnyRole(GymRole.Member))
            {
                return MessagingErrors.CantWriteTo.ToProblem(); // staff reply in the inbox; they don't open one with themselves
            }

            if (request.StaffGymUserId is { } toStaff)
            {
                var person = await tenancy.GetGymUserAsync(gymId, toStaff, cancellationToken);
                if (person is not { Status: "Active" } || !person.Roles.Any(r => r is "Trainer" or "Specialist") || toStaff == me)
                {
                    return MessagingErrors.CantWriteTo.ToProblem();
                }
            }

            (member, staff) = (me, request.StaffGymUserId);
        }

        var conversation = await FindAsync(db, member, staff, cancellationToken);
        if (conversation is null)
        {
            conversation = staff is { } s ? Conversation.WithStaff(gymId, member, s) : Conversation.WithGym(gymId, member);
            db.Conversations.Add(conversation);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                db.ChangeTracker.Clear(); // opened at the same moment from another device
                conversation = (await FindAsync(db, member, staff, cancellationToken))!;
            }
        }

        var responses = await ResponsesAsync([conversation], c => c.MemberGymUserId == me, tenant, db, tenancy, identity, cancellationToken);
        return TypedResults.Ok(responses[0]);
    }

    private static async Task<Ok<List<ContactResponse>>> ContactsAsync(ITenantContext tenant, ITenancyApi tenancy, IIdentityApi identity, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        var staff = (await tenancy.GetTrainersAndSpecialistsAsync(gymId, cancellationToken)).Where(p => p.Id != tenant.GymUserId).ToList();
        var names = await NamesAsync(gymId, [.. staff.Select(p => p.Id)], tenancy, identity, cancellationToken);
        return TypedResults.Ok(staff
            .Select(p => new ContactResponse(p.Id, names.GetValueOrDefault(p.Id, ""), p.Roles.Contains("Trainer") ? "Trainer" : "Specialist"))
            .Where(c => c.Name != "")
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList());
    }

    private static Task<Conversation?> FindAsync(MessagingDbContext db, Guid member, Guid? staff, CancellationToken cancellationToken) =>
        db.Conversations.FirstOrDefaultAsync(c => c.MemberGymUserId == member && c.StaffGymUserId == staff, cancellationToken);

    private static async Task<Results<Ok<MessagePage>, ProblemHttpResult>> MessagesAsync(
        Guid id, Guid? cursor, int? limit, ITenantContext tenant, MessagingDbContext db, ITenancyApi tenancy, IIdentityApi identity,
        CancellationToken cancellationToken)
    {
        if (await db.Conversations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken) is not { } conversation
            || SideOf(conversation, tenant) is not { } side)
        {
            return MessagingErrors.ConversationNotFound.ToProblem();
        }

        var take = Math.Clamp(limit ?? 30, 1, 100);
        var rows = await db.Messages.AsNoTracking().Where(m => m.ConversationId == id && (cursor == null || m.Id.CompareTo(cursor.Value) < 0))
            .OrderByDescending(m => m.Id).Take(take + 1).ToListAsync(cancellationToken);
        var page = rows.Take(take).ToList();
        var names = await NamesAsync(tenant.GymId!.Value, [.. page.Select(m => m.SenderGymUserId).Distinct()], tenancy, identity, cancellationToken);
        var me = tenant.GymUserId!.Value;
        var items = page.Select(m => new MessageResponse(
            m.Id, m.SenderGymUserId, names.GetValueOrDefault(m.SenderGymUserId, ""), m.FromMember, m.Body, m.CreatedAt, m.EditedAt, m.DeletedAt is not null,
            m.SenderGymUserId == me)).ToList();
        var otherRead = side == Side.Member ? conversation.StaffLastReadAt : conversation.MemberLastReadAt;
        return TypedResults.Ok(new MessagePage(items, rows.Count > take ? page[^1].Id : null, otherRead));
    }

    private static async Task<Results<Created<MessageResponse>, ProblemHttpResult>> SendAsync(
        Guid id, SendMessageRequest request, ITenantContext tenant, ICurrentUser user, MessagingDbContext db, ITenancyApi tenancy, IIdentityApi identity,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await db.Conversations.FirstOrDefaultAsync(c => c.Id == id, cancellationToken) is not { } conversation
            || SideOf(conversation, tenant) is not { } side || side == Side.Moderator)
        {
            return MessagingErrors.ConversationNotFound.ToProblem();
        }

        if (side == Side.Member && conversation.BlockedAt is not null)
        {
            return MessagingErrors.Blocked.ToProblem();
        }

        var me = tenant.GymUserId!.Value;
        var message = conversation.Send(me, user.UserId!.Value, side == Side.Member, request.Body, clock.GetUtcNow());
        db.Messages.Add(message);
        await db.SaveChangesAsync(cancellationToken);
        var names = await NamesAsync(tenant.GymId!.Value, [me], tenancy, identity, cancellationToken);
        return TypedResults.Created(
            $"/api/v1/gyms/{tenant.GymId}/conversations/{id}/messages",
            new MessageResponse(message.Id, me, names.GetValueOrDefault(me, ""), message.FromMember, message.Body, message.CreatedAt, null, false, true));
    }

    private static async Task<Results<Ok<MessageResponse>, ProblemHttpResult>> EditAsync(
        Guid id, SendMessageRequest request, ITenantContext tenant, MessagingDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await OwnMessageAsync(id, tenant, db, cancellationToken) is not { } message)
        {
            return MessagingErrors.MessageNotFound.ToProblem();
        }

        message.Edit(request.Body, clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(new MessageResponse(message.Id, message.SenderGymUserId, "", message.FromMember, message.Body, message.CreatedAt, message.EditedAt, false, true));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(Guid id, ITenantContext tenant, MessagingDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await OwnMessageAsync(id, tenant, db, cancellationToken) is not { } message)
        {
            return MessagingErrors.MessageNotFound.ToProblem();
        }

        message.Delete(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static Task<Message?> OwnMessageAsync(Guid id, ITenantContext tenant, MessagingDbContext db, CancellationToken cancellationToken) =>
        db.Messages.FirstOrDefaultAsync(m => m.Id == id && m.SenderGymUserId == tenant.GymUserId && m.DeletedAt == null, cancellationToken);

    private static async Task<Results<NoContent, ProblemHttpResult>> ReadAsync(Guid id, ITenantContext tenant, MessagingDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await db.Conversations.FirstOrDefaultAsync(c => c.Id == id, cancellationToken) is not { } conversation
            || SideOf(conversation, tenant) is not { } side || side == Side.Moderator)
        {
            return MessagingErrors.ConversationNotFound.ToProblem();
        }

        conversation.MarkRead(side == Side.Member, clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<ConversationResponse>, ProblemHttpResult>> BlockAsync(
        Guid id, bool block, ITenantContext tenant, MessagingDbContext db, ITenancyApi tenancy, IIdentityApi identity, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (await db.Conversations.FirstOrDefaultAsync(c => c.Id == id, cancellationToken) is not { } conversation
            || SideOf(conversation, tenant) is not (Side.Staff or Side.Gym))
        {
            return MessagingErrors.ConversationNotFound.ToProblem(); // only the gym side closes a conversation
        }

        if (block)
        {
            conversation.Block(tenant.GymUserId!.Value, clock.GetUtcNow());
        }
        else
        {
            conversation.Unblock();
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok((await ResponsesAsync([conversation], _ => false, tenant, db, tenancy, identity, cancellationToken))[0]);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ReportAsync(
        Guid id, ReportConversationRequest request, ITenantContext tenant, MessagingDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await db.Conversations.FirstOrDefaultAsync(c => c.Id == id, cancellationToken) is not { } conversation
            || SideOf(conversation, tenant) is not (Side.Member or Side.Staff or Side.Gym))
        {
            return MessagingErrors.ConversationNotFound.ToProblem();
        }

        conversation.Report(tenant.GymUserId!.Value, request.Reason, clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    /// <param name="memberSide">Which conversations the caller reads as the member (unread = the other side's messages).</param>
    private static async Task<List<ConversationResponse>> ResponsesAsync(
        List<Conversation> rows, Func<Conversation, bool> memberSide, ITenantContext tenant, MessagingDbContext db, ITenancyApi tenancy,
        IIdentityApi identity, CancellationToken cancellationToken)
    {
        var ids = rows.Select(c => c.Id).ToList();
        var unread = await db.Messages.AsNoTracking()
            .Where(m => ids.Contains(m.ConversationId) && m.DeletedAt == null)
            .Select(m => new { m.ConversationId, m.FromMember, m.CreatedAt })
            .ToListAsync(cancellationToken);
        var people = rows.SelectMany(c => new[] { (Guid?)c.MemberGymUserId, c.StaffGymUserId }).OfType<Guid>().Distinct().ToList();
        var names = await NamesAsync(tenant.GymId!.Value, people, tenancy, identity, cancellationToken);

        return [.. rows.Select(c =>
        {
            var asMember = memberSide(c);
            var readAt = asMember ? c.MemberLastReadAt : c.StaffLastReadAt;
            var count = unread.Count(m => m.ConversationId == c.Id && m.FromMember != asMember && (readAt == null || m.CreatedAt > readAt));
            return new ConversationResponse(
                c.Id, c.Type.ToString(), new PersonRef(c.MemberGymUserId, names.GetValueOrDefault(c.MemberGymUserId, "")),
                c.StaffGymUserId is { } s ? new PersonRef(s, names.GetValueOrDefault(s, "")) : null,
                c.LastMessageAt, c.LastMessagePreview, count, c.BlockedAt is not null, c.ReportedAt is not null,
                tenant.HasPermission(Permissions.MessagesModerate) ? c.ReportReason : null);
        })];
    }

    private static async Task<Dictionary<Guid, string>> NamesAsync(
        Guid gymId, List<Guid> gymUserIds, ITenancyApi tenancy, IIdentityApi identity, CancellationToken cancellationToken)
    {
        if (gymUserIds.Count == 0)
        {
            return [];
        }

        var people = await tenancy.GetGymUsersAsync(gymId, gymUserIds, cancellationToken);
        var contacts = (await identity.GetContactsAsync([.. people.Select(p => p.UserId)], cancellationToken)).ToDictionary(c => c.UserId);
        return people.Where(p => contacts.ContainsKey(p.UserId))
            .ToDictionary(p => p.Id, p => $"{contacts[p.UserId].FirstName} {contacts[p.UserId].LastName}".Trim());
    }
}
