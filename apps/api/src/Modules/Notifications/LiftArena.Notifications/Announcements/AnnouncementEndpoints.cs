using System.Text.Json;
using FluentValidation;
using LiftArena.Billing.Contracts;
using LiftArena.CheckIn.Contracts;
using LiftArena.Notifications.Domain;
using LiftArena.Notifications.InApp;
using LiftArena.Notifications.Persistence;
using LiftArena.Scheduling.Contracts;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.Notifications.Announcements;

/// <summary>
/// Who an announcement goes to (#187). Every filled part must match. Empty lists and nulls mean "any".
/// </summary>
/// <param name="Statuses">Membership: "Active", "Frozen", "Overdue", "Expired" (within <paramref name="ExpiredWithinDays"/>), "Never".</param>
/// <param name="ServiceIds">Used one of these services in the last <paramref name="UsedWithinDays"/> days.</param>
/// <param name="ClassTypeIds">Came to one of these class types in the last <paramref name="AttendedWithinDays"/> days.</param>
/// <param name="TrainerGymUserIds">Trains with one of these trainers now.</param>
/// <param name="InactiveDays">No check-in for this many days.</param>
/// <param name="People">Hand-picked people.</param>
internal sealed record Audience(
    IReadOnlyList<string>? Roles = null,
    IReadOnlyList<Guid>? LocationIds = null,
    IReadOnlyList<string>? Statuses = null,
    int? ExpiredWithinDays = null,
    IReadOnlyList<Guid>? OfferIds = null,
    IReadOnlyList<Guid>? ServiceIds = null,
    int? UsedWithinDays = null,
    IReadOnlyList<Guid>? ClassTypeIds = null,
    int? AttendedWithinDays = null,
    IReadOnlyList<Guid>? TrainerGymUserIds = null,
    int? InactiveDays = null,
    int? JoinedWithinDays = null,
    IReadOnlyList<Guid>? People = null);

internal sealed record AnnouncementRequest(
    string? TitleMk, string? BodyMk, string? TitleEn, string? BodyEn, Audience Audience, bool SendEmail, DateTimeOffset? ScheduledFor);

internal sealed record AudienceCountResponse(int Count);

internal sealed record SavedAudienceRequest(string Name, Audience Audience);

internal sealed record SavedAudienceResponse(Guid Id, string Name, Audience Audience)
{
    public static SavedAudienceResponse From(SavedAudience a) =>
        new(a.Id, a.Name, JsonSerializer.Deserialize<Audience>(a.AudienceFilter, JsonSerializerOptions.Web) ?? new Audience());
}

internal sealed class SavedAudienceValidator : AbstractValidator<SavedAudienceRequest>
{
    public SavedAudienceValidator()
    {
        RuleFor(r => r.Name).NotEmpty().WithErrorCode("common.required").MaximumLength(SavedAudience.MaxName).WithErrorCode("common.too_long");
        RuleFor(r => r.Audience).NotNull().SetValidator(new AudienceValidator());
    }
}

internal sealed record AnnouncementResponse(
    Guid Id, string? TitleMk, string? BodyMk, string? TitleEn, string? BodyEn, bool SendEmail, DateTimeOffset ScheduledFor, DateTimeOffset? SentAt,
    DateTimeOffset? CancelledAt, int? RecipientCount, DateTimeOffset CreatedAt)
{
    public static AnnouncementResponse From(Announcement a) =>
        new(a.Id, a.TitleMk, a.BodyMk, a.TitleEn, a.BodyEn, a.SendEmail, a.ScheduledFor, a.SentAt, a.CancelledAt, a.RecipientCount, a.CreatedAt);
}

internal sealed class AudienceValidator : AbstractValidator<Audience>
{
    private static readonly string[] Roles = ["Owner", "Manager", "FrontDesk", "Trainer", "Specialist", "Member"];
    private static readonly string[] Statuses = ["Active", "Frozen", "Overdue", "Expired", "Never"];

    public AudienceValidator()
    {
        RuleForEach(a => a.Roles).Must(Roles.Contains).WithErrorCode("notifications.audience_invalid");
        RuleForEach(a => a.Statuses).Must(Statuses.Contains).WithErrorCode("notifications.audience_invalid");
        RuleFor(a => a.ExpiredWithinDays).InclusiveBetween(1, 365).WithErrorCode("notifications.audience_invalid");
        RuleFor(a => a.UsedWithinDays).InclusiveBetween(1, 365).WithErrorCode("notifications.audience_invalid");
        RuleFor(a => a.AttendedWithinDays).InclusiveBetween(1, 365).WithErrorCode("notifications.audience_invalid");
        RuleFor(a => a.InactiveDays).InclusiveBetween(1, 365).WithErrorCode("notifications.audience_invalid");
        RuleFor(a => a.JoinedWithinDays).InclusiveBetween(1, 365).WithErrorCode("notifications.audience_invalid");
    }
}

internal sealed class AnnouncementValidator : AbstractValidator<AnnouncementRequest>
{
    public AnnouncementValidator(TimeProvider clock)
    {
        RuleFor(r => r).Must(r => (!string.IsNullOrWhiteSpace(r.TitleMk) && !string.IsNullOrWhiteSpace(r.BodyMk))
                || (!string.IsNullOrWhiteSpace(r.TitleEn) && !string.IsNullOrWhiteSpace(r.BodyEn)))
            .WithErrorCode("notifications.announcement_text_required").OverridePropertyName("titleMk");
        RuleFor(r => r.TitleMk).MaximumLength(Announcement.MaxTitle).WithErrorCode("common.too_long");
        RuleFor(r => r.TitleEn).MaximumLength(Announcement.MaxTitle).WithErrorCode("common.too_long");
        RuleFor(r => r.BodyMk).MaximumLength(Announcement.MaxBody).WithErrorCode("common.too_long");
        RuleFor(r => r.BodyEn).MaximumLength(Announcement.MaxBody).WithErrorCode("common.too_long");
        RuleFor(r => r.Audience).NotNull().SetValidator(new AudienceValidator());
        RuleFor(r => r.ScheduledFor).Must(at => at is null || at <= clock.GetUtcNow().AddDays(90))
            .WithErrorCode("notifications.schedule_invalid");
    }
}

/// <summary>
/// Finds the people of an audience (#187). Each module answers its own part of the filter with parameterized queries
/// (Tenancy: roles, locations, joined, hand-picked; Billing: membership, offers, services used, trainers; Scheduling:
/// class types attended; Check-in: inactive); the parts narrow the same list, so every filled part must match.
/// </summary>
internal sealed class AudienceEngine(ITenancyApi tenancy, IBillingApi billing, ISchedulingApi scheduling, ICheckInApi checkIn, TimeProvider clock)
{
    public async Task<IReadOnlyList<Guid>> FindAsync(Audience audience, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        IReadOnlyCollection<Guid> people = await tenancy.GetAudienceAsync(
            new TenancyAudience(audience.Roles, audience.LocationIds, audience.JoinedWithinDays is { } joined ? now.AddDays(-joined) : null, audience.People),
            cancellationToken);

        var billingPart = new BillingAudience(audience.Statuses, audience.ExpiredWithinDays, audience.OfferIds, TrainerGymUserIds: audience.TrainerGymUserIds);
        if (!billingPart.IsEmpty && people.Count > 0)
        {
            people = await billing.NarrowAudienceAsync(people, billingPart, now, cancellationToken);
        }

        if (audience.ServiceIds is { Count: > 0 } services && people.Count > 0)
        {
            // Limited services are in Billing's usage ledger (classes, appointments, sauna visits); unlimited gym entry isn't,
            // so check-ins count too.
            var since = now.AddDays(-(audience.UsedWithinDays ?? 30));
            var fromLedger = await billing.NarrowAudienceAsync(people, new BillingAudience(ServiceIds: services, UsedSince: since), now, cancellationToken);
            var fromDoor = await checkIn.CheckedInForSinceAsync(people, services, since, cancellationToken);
            people = [.. fromLedger.Union(fromDoor)];
        }

        if (audience.ClassTypeIds is { Count: > 0 } classTypes && people.Count > 0)
        {
            people = await scheduling.AttendedClassTypesAsync(people, classTypes, now.AddDays(-(audience.AttendedWithinDays ?? 30)), cancellationToken);
        }

        if (audience.InactiveDays is { } inactive && people.Count > 0)
        {
            people = await checkIn.NotCheckedInSinceAsync(people, now.AddDays(-inactive), cancellationToken);
        }

        return [.. people];
    }
}

/// <summary>
/// Sends one announcement (#187), once: claiming it is an atomic "sent_at IS NULL" update, so the minute job and a
/// "send now" can't both send it. Recipients are saved; each gets an in-app notification + push (and email if chosen),
/// unless they turned announcements off (then it stays in their inbox only).
/// </summary>
internal sealed class AnnouncementSender(NotificationsDbContext db, AudienceEngine audiences, NotificationWriter writer, TimeProvider clock)
{
    public async Task<bool> SendAsync(Guid announcementId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var claimed = await db.Announcements
            .Where(a => a.Id == announcementId && a.SentAt == null && a.CancelledAt == null)
            .ExecuteUpdateAsync(a => a.SetProperty(x => x.SentAt, now), cancellationToken);
        if (claimed == 0)
        {
            return false;
        }

        var announcement = await db.Announcements.AsNoTracking().SingleAsync(a => a.Id == announcementId, cancellationToken);
        var audience = JsonSerializer.Deserialize<Audience>(announcement.AudienceFilter, JsonSerializerOptions.Web) ?? new Audience();
        var people = await audiences.FindAsync(audience, cancellationToken);
        db.AnnouncementRecipients.AddRange(people.Select(p => new AnnouncementRecipient(announcement.TenantGymId, announcement.Id, p)));
        await db.Announcements.Where(a => a.Id == announcementId)
            .ExecuteUpdateAsync(a => a.SetProperty(x => x.RecipientCount, people.Count), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        foreach (var person in people)
        {
            await writer.NotifyAsync(
                announcement.TenantGymId, person, "announcement", NotificationCategory.Announcements, $"announcement:{announcement.Id}",
                announcement.TextFor, "announcements", announcement.SendEmail, cancellationToken);
        }

        return true;
    }

    /// <summary>The minute job: every due announcement of every gym, each sent with its gym selected.</summary>
    public static async Task<int> SendDueAsync(IServiceScopeFactory scopes, NotificationsDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var due = await db.Announcements.AsNoTracking().Where(a => a.SentAt == null && a.CancelledAt == null && a.ScheduledFor <= now)
            .Select(a => new { a.Id, a.TenantGymId }).ToListAsync(cancellationToken);
        var sent = 0;
        foreach (var item in due)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(item.TenantGymId);
            if (await scope.ServiceProvider.GetRequiredService<AnnouncementSender>().SendAsync(item.Id, cancellationToken))
            {
                sent++;
            }
        }

        return sent;
    }
}

internal static class AnnouncementErrors
{
    public static readonly SharedKernel.Domain.Error NotFound =
        SharedKernel.Domain.Error.NotFound("notifications.announcement_not_found", "No such scheduled announcement.");

    public static readonly SharedKernel.Domain.Error AudienceNotFound =
        SharedKernel.Domain.Error.NotFound("notifications.audience_not_found", "No such saved audience.");

    public static readonly SharedKernel.Domain.Error AudienceNameTaken =
        SharedKernel.Domain.Error.Conflict("notifications.audience_name_taken", "An audience with this name is already saved.");
}

internal static class AnnouncementEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapPost("/announcements/preview", PreviewAsync).WithName("PreviewAnnouncementAudience").WithTags("Announcements")
            .WithSummary("How many people an audience reaches now").WithValidation<Audience>().RequirePermission(Permissions.AnnouncementsSend);
        gym.MapGet("/announcements", ListAsync).WithName("GetAnnouncements").WithTags("Announcements")
            .WithSummary("Scheduled and sent announcements, newest first").RequirePermission(Permissions.AnnouncementsSend);
        gym.MapPost("/announcements", CreateAsync).WithName("CreateAnnouncement").WithTags("Announcements")
            .WithSummary("Send an announcement now, or schedule it").WithValidation<AnnouncementRequest>().RequirePermission(Permissions.AnnouncementsSend);
        gym.MapGet("/saved-audiences", SavedListAsync).WithName("GetSavedAudiences").WithTags("Announcements")
            .WithSummary("Audiences kept under a name").RequirePermission(Permissions.AnnouncementsSend);
        gym.MapPost("/saved-audiences", SaveAsync).WithName("SaveAudience").WithTags("Announcements")
            .WithSummary("Keep an audience under a name").WithValidation<SavedAudienceRequest>().RequirePermission(Permissions.AnnouncementsSend)
            .ProducesProblem(StatusCodes.Status409Conflict);
        gym.MapDelete("/saved-audiences/{id:guid}", ForgetAsync).WithName("DeleteSavedAudience").WithTags("Announcements")
            .WithSummary("Forget a saved audience").RequirePermission(Permissions.AnnouncementsSend).ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapPost("/announcements/{id:guid}/cancel", CancelAsync).WithName("CancelAnnouncement").WithTags("Announcements")
            .WithSummary("Cancel a scheduled announcement").RequirePermission(Permissions.AnnouncementsSend).ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Ok<AudienceCountResponse>> PreviewAsync(Audience audience, AudienceEngine audiences, CancellationToken cancellationToken) =>
        TypedResults.Ok(new AudienceCountResponse((await audiences.FindAsync(audience, cancellationToken)).Count));

    private static async Task<Ok<List<AnnouncementResponse>>> ListAsync(ITenantContext tenant, NotificationsDbContext db, CancellationToken cancellationToken)
    {
        var rows = await db.Announcements.AsNoTracking().Where(a => a.TenantGymId == tenant.GymId).OrderByDescending(a => a.Id).Take(100).ToListAsync(cancellationToken);
        return TypedResults.Ok(rows.Select(AnnouncementResponse.From).ToList());
    }

    private static async Task<Created<AnnouncementResponse>> CreateAsync(
        AnnouncementRequest request, ITenantContext tenant, NotificationsDbContext db, AnnouncementSender sender, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var at = request.ScheduledFor is { } later && later > now ? later.ToUniversalTime() : now;
        var announcement = Announcement.Create(
            tenant.GymId!.Value, request.TitleMk, request.BodyMk, request.TitleEn, request.BodyEn, JsonSerializer.Serialize(request.Audience, JsonSerializerOptions.Web),
            request.SendEmail, at, tenant.GymUserId!.Value);
        db.Announcements.Add(announcement);
        await db.SaveChangesAsync(cancellationToken);
        if (at <= now)
        {
            await sender.SendAsync(announcement.Id, cancellationToken); // "send now": in this request (the job would also pick it up)
        }

        var saved = await db.Announcements.AsNoTracking().SingleAsync(a => a.Id == announcement.Id, cancellationToken);
        return TypedResults.Created($"/api/v1/gyms/{tenant.GymId}/announcements/{saved.Id}", AnnouncementResponse.From(saved));
    }

    private static async Task<Ok<List<SavedAudienceResponse>>> SavedListAsync(ITenantContext tenant, NotificationsDbContext db, CancellationToken cancellationToken) =>
        TypedResults.Ok((await db.SavedAudiences.AsNoTracking().Where(a => a.TenantGymId == tenant.GymId).OrderBy(a => a.Name).ToListAsync(cancellationToken))
            .Select(SavedAudienceResponse.From).ToList());

    private static async Task<Results<Created<SavedAudienceResponse>, ProblemHttpResult>> SaveAsync(
        SavedAudienceRequest request, ITenantContext tenant, NotificationsDbContext db, CancellationToken cancellationToken)
    {
        var audience = SavedAudience.Create(tenant.GymId!.Value, request.Name, JsonSerializer.Serialize(request.Audience, JsonSerializerOptions.Web));
        db.SavedAudiences.Add(audience);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return AnnouncementErrors.AudienceNameTaken.ToProblem();
        }

        return TypedResults.Created($"/api/v1/gyms/{tenant.GymId}/saved-audiences/{audience.Id}", SavedAudienceResponse.From(audience));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ForgetAsync(Guid id, ITenantContext tenant, NotificationsDbContext db, CancellationToken cancellationToken) =>
        await db.SavedAudiences.Where(a => a.Id == id && a.TenantGymId == tenant.GymId).ExecuteDeleteAsync(cancellationToken) == 0
            ? AnnouncementErrors.AudienceNotFound.ToProblem()
            : TypedResults.NoContent();

    private static async Task<Results<Ok<AnnouncementResponse>, ProblemHttpResult>> CancelAsync(
        Guid id, ITenantContext tenant, NotificationsDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await db.Announcements.FirstOrDefaultAsync(a => a.Id == id && a.TenantGymId == tenant.GymId && a.SentAt == null, cancellationToken) is not { } announcement)
        {
            return AnnouncementErrors.NotFound.ToProblem();
        }

        announcement.Cancel(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(AnnouncementResponse.From(announcement));
    }
}
