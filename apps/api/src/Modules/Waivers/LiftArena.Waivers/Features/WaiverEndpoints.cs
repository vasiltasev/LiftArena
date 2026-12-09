using FluentValidation;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Storage;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using LiftArena.Waivers.Domain;
using LiftArena.Waivers.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LiftArena.Waivers.Features;

internal sealed record WaiverResponse(Guid Id, int Version, string Title, string Body, bool RequiresResign, DateTimeOffset? PublishedAt)
{
    public static WaiverResponse From(WaiverTemplate t) => new(t.Id, t.Version, t.Title, t.Body, t.RequiresResign, t.PublishedAt);
}

/// <param name="Saved">False when no draft exists yet and this is the starter text.</param>
internal sealed record DraftResponse(string Title, string Body, bool RequiresResign, bool Saved, int? ActiveVersion);

internal sealed record DraftRequest(string Title, string Body, bool RequiresResign);

internal sealed record SignatureDto(int Width, int Height, IReadOnlyList<string> Strokes);

/// <param name="Signature">Drawn on the phone; leave out on the web, where the typed name is the signature.</param>
/// <param name="GuardianName">Required for people under 18.</param>
/// <param name="GuardianSignature">Required for people under 18 when the person's own signature is drawn.</param>
internal sealed record SignWaiverRequest(Guid TemplateId, string SignedName, SignatureDto? Signature = null, string? GuardianName = null, SignatureDto? GuardianSignature = null);

internal sealed record SignatureSummary(Guid Id, int Version, string SignedName, string? GuardianName, DateTimeOffset SignedAt, Uri? PdfUrl);

/// <param name="IsMinor">Under 18 today: the app asks for a guardian.</param>
internal sealed record WaiverStatusResponse(bool NeedsSignature, bool IsMinor, WaiverResponse? Active, SignatureSummary? Signed);

internal sealed class DraftValidator : AbstractValidator<DraftRequest>
{
    public DraftValidator()
    {
        RuleFor(r => r.Title).Must(t => !string.IsNullOrWhiteSpace(t)).WithErrorCode("common.required").MaximumLength(200).WithErrorCode("common.too_long");
        RuleFor(r => r.Body).Must(b => !string.IsNullOrWhiteSpace(b)).WithErrorCode("common.required").MaximumLength(20000).WithErrorCode("common.too_long");
    }
}

internal sealed class SignWaiverValidator : AbstractValidator<SignWaiverRequest>
{
    public SignWaiverValidator()
    {
        RuleFor(r => r.SignedName).Must(n => !string.IsNullOrWhiteSpace(n)).WithErrorCode("common.required").MaximumLength(200).WithErrorCode("common.too_long");
        RuleFor(r => r.GuardianName).MaximumLength(200).WithErrorCode("common.too_long");
        RuleFor(r => r.Signature).Must(s => s is null || ToDrawn(s).IsValid()).WithErrorCode(WaiverErrors.SignatureInvalid);
        RuleFor(r => r.GuardianSignature).Must(s => s is null || ToDrawn(s).IsValid()).WithErrorCode(WaiverErrors.SignatureInvalid);
    }

    public static DrawnSignature ToDrawn(SignatureDto s) => new(s.Width, s.Height, s.Strokes ?? []);
}

/// <summary>
/// The gym's waiver (#39): the owner writes and publishes versions; everyone at the gym reads the active one and signs
/// it (members before their first entry); the desk sees whether a member signed. Signatures are stored as SVG files in
/// a private container; the PDF copy is made in the background (WaiverSigned) and emailed.
/// </summary>
internal static class WaiverEndpoints
{
    public const string SignaturesContainer = "signatures";
    public const string PdfContainer = "waivers";

    public static void Map(RouteGroupBuilder gym)
    {
        var waiver = gym.MapGroup("/waiver").WithTags("Waivers");

        waiver.MapGet("/", ActiveAsync).WithName("GetWaiver").WithSummary("The waiver members sign now").RequirePermission(Permissions.WaiverSign)
            .ProducesProblem(StatusCodes.Status404NotFound);

        waiver.MapGet("/draft", DraftAsync).WithName("GetWaiverDraft").WithSummary("The draft, or a starter text if there is none")
            .RequirePermission(Permissions.WaiverManage);

        waiver.MapPut("/draft", SaveDraftAsync).WithName("SaveWaiverDraft").WithSummary("Save the draft")
            .WithValidation<DraftRequest>().RequirePermission(Permissions.WaiverManage);

        waiver.MapPost("/draft/publish", PublishAsync).WithName("PublishWaiver").WithSummary("Publish the draft as the next version")
            .RequirePermission(Permissions.WaiverManage).ProducesProblem(StatusCodes.Status404NotFound);

        waiver.MapPost("/sign", SignAsync).WithName("SignWaiver").WithSummary("Sign the active version")
            .WithValidation<SignWaiverRequest>().RequirePermission(Permissions.WaiverSign)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapGet("/me/waiver", MineAsync).WithName("GetMyWaiver").WithTags("Waivers")
            .WithSummary("Whether I need to sign, and my signature").RequirePermission(Permissions.WaiverSign);

        gym.MapGet("/members/{gymUserId:guid}/waiver", MemberAsync).WithName("GetMemberWaiver").WithTags("Waivers")
            .WithSummary("A member's waiver status, with a link to the signed PDF").RequirePermission(Permissions.MembersRead)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static Task<WaiverTemplate?> ActiveTemplateAsync(WaiversDbContext db, CancellationToken ct) =>
        db.Templates.FirstOrDefaultAsync(t => t.IsActive, ct);

    private static async Task<Results<Ok<WaiverResponse>, ProblemHttpResult>> ActiveAsync(WaiversDbContext db, CancellationToken cancellationToken) =>
        await ActiveTemplateAsync(db, cancellationToken) is { } active ? TypedResults.Ok(WaiverResponse.From(active)) : WaiverErrors.NoWaiver.ToProblem();

    private static async Task<Ok<DraftResponse>> DraftAsync(ITenantContext tenant, WaiversDbContext db, ITenancyApi tenancy, CancellationToken cancellationToken)
    {
        var active = await ActiveTemplateAsync(db, cancellationToken);
        if (await db.Templates.FirstOrDefaultAsync(t => t.PublishedAt == null, cancellationToken) is { } draft)
        {
            return TypedResults.Ok(new DraftResponse(draft.Title, draft.Body, draft.RequiresResign, true, active?.Version));
        }

        if (active is not null)
        {
            return TypedResults.Ok(new DraftResponse(active.Title, active.Body, false, false, active.Version)); // start from what's published
        }

        var gym = (await tenancy.GetGymByIdAsync(tenant.GymId!.Value, cancellationToken))!;
        var (title, body) = StarterWaiver.For(gym.DefaultLanguage, gym.Name);
        return TypedResults.Ok(new DraftResponse(title, body, false, false, null));
    }

    private static async Task<Ok<DraftResponse>> SaveDraftAsync(DraftRequest request, ITenantContext tenant, WaiversDbContext db, CancellationToken cancellationToken)
    {
        var draft = await db.Templates.FirstOrDefaultAsync(t => t.PublishedAt == null, cancellationToken);
        if (draft is null)
        {
            draft = WaiverTemplate.Draft(tenant.GymId!.Value, request.Title, request.Body, request.RequiresResign);
            db.Templates.Add(draft);
        }
        else
        {
            draft.ChangeDraft(request.Title, request.Body, request.RequiresResign);
        }

        await db.SaveChangesAsync(cancellationToken);
        var active = await ActiveTemplateAsync(db, cancellationToken);
        return TypedResults.Ok(new DraftResponse(draft.Title, draft.Body, draft.RequiresResign, true, active?.Version));
    }

    private static async Task<Results<Ok<WaiverResponse>, ProblemHttpResult>> PublishAsync(WaiversDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await db.Templates.FirstOrDefaultAsync(t => t.PublishedAt == null, cancellationToken) is not { } draft)
        {
            return WaiverErrors.NoDraft.ToProblem();
        }

        var previous = await ActiveTemplateAsync(db, cancellationToken);
        var next = (await db.Templates.Where(t => t.PublishedAt != null).MaxAsync(t => (int?)t.Version, cancellationToken) ?? 0) + 1;
        previous?.Retire();
        draft.Publish(next, clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(WaiverResponse.From(draft));
    }

    private static async Task<Results<Created<SignatureSummary>, ProblemHttpResult>> SignAsync(
        SignWaiverRequest request, ITenantContext tenant, ICurrentUser currentUser, WaiversDbContext db, IIdentityApi identity, ITenancyApi tenancy,
        IFileStorage files, HttpContext http, TimeProvider clock, CancellationToken cancellationToken)
    {
        var active = await ActiveTemplateAsync(db, cancellationToken);
        if (active is null)
        {
            return WaiverErrors.NoWaiver.ToProblem();
        }

        if (active.Id != request.TemplateId)
        {
            return WaiverErrors.WaiverChanged.ToProblem(); // they read another version than the one active now
        }

        var gymUserId = tenant.GymUserId!.Value;
        if (await db.Signatures.AnyAsync(s => s.GymUserId == gymUserId && s.Version == active.Version, cancellationToken))
        {
            return WaiverErrors.AlreadySigned.ToProblem();
        }

        var now = clock.GetUtcNow();
        if (await IsMinorAsync(identity, tenancy, tenant.GymId!.Value, currentUser.UserId!.Value, now, cancellationToken))
        {
            if (string.IsNullOrWhiteSpace(request.GuardianName))
            {
                return ValidationProblems.Field("guardianName", WaiverErrors.GuardianRequired);
            }

            if (request.Signature is not null && request.GuardianSignature is null)
            {
                return ValidationProblems.Field("guardianSignature", WaiverErrors.GuardianSignatureRequired);
            }
        }

        var signed = SignedWaiver.Sign(active, gymUserId, request.SignedName, null, request.GuardianName, null, http.Connection.RemoteIpAddress?.ToString(), now);
        signed.AttachSignatures(
            await StoreSignatureAsync(files, tenant.GymId!.Value, signed.Id, "member", request.Signature, cancellationToken),
            await StoreSignatureAsync(files, tenant.GymId!.Value, signed.Id, "guardian", request.GuardianSignature, cancellationToken));
        db.Signatures.Add(signed);
        try
        {
            await db.SaveChangesAsync(cancellationToken); // the signature and the "make the PDF" event together
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return WaiverErrors.AlreadySigned.ToProblem(); // signed twice at the same moment
        }

        return TypedResults.Created($"/api/v1/gyms/{tenant.GymId}/me/waiver", new SignatureSummary(signed.Id, signed.Version, signed.SignedName, signed.GuardianName, signed.SignedAt, null));
    }

    private static async Task<Ok<WaiverStatusResponse>> MineAsync(
        ITenantContext tenant, ICurrentUser currentUser, WaiversDbContext db, IIdentityApi identity, ITenancyApi tenancy, IFileStorage files,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        var isMinor = await IsMinorAsync(identity, tenancy, tenant.GymId!.Value, currentUser.UserId!.Value, clock.GetUtcNow(), cancellationToken);
        return TypedResults.Ok(await StatusAsync(db, files, tenant.GymUserId!.Value, isMinor, cancellationToken));
    }

    private static async Task<Results<Ok<WaiverStatusResponse>, ProblemHttpResult>> MemberAsync(
        Guid gymUserId, ITenantContext tenant, WaiversDbContext db, ITenancyApi tenancy, IIdentityApi identity, IFileStorage files, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (await tenancy.GetGymUserAsync(tenant.GymId!.Value, gymUserId, cancellationToken) is not { } member)
        {
            return WaiverErrors.MemberNotFound.ToProblem();
        }

        var isMinor = await IsMinorAsync(identity, tenancy, tenant.GymId!.Value, member.UserId, clock.GetUtcNow(), cancellationToken);
        return TypedResults.Ok(await StatusAsync(db, files, gymUserId, isMinor, cancellationToken));
    }

    private static async Task<WaiverStatusResponse> StatusAsync(WaiversDbContext db, IFileStorage files, Guid gymUserId, bool isMinor, CancellationToken cancellationToken)
    {
        var published = await db.Templates.AsNoTracking().Where(t => t.PublishedAt != null).ToListAsync(cancellationToken);
        var latest = await db.Signatures.AsNoTracking().Where(s => s.GymUserId == gymUserId).OrderByDescending(s => s.Version).FirstOrDefaultAsync(cancellationToken);
        var active = published.FirstOrDefault(t => t.IsActive);
        var pdf = latest?.PdfBlob is { } blob ? (await files.CreateReadLinkAsync(PdfContainer, blob, TimeSpan.FromMinutes(10), cancellationToken)).Url : null;
        return new WaiverStatusResponse(
            !WaiverRules.Covers(published, latest?.Version), isMinor, active is null ? null : WaiverResponse.From(active),
            latest is null ? null : new SignatureSummary(latest.Id, latest.Version, latest.SignedName, latest.GuardianName, latest.SignedAt, pdf));
    }

    /// <summary>Under 18 today in the gym's time zone, from the date of birth in the person's profile.</summary>
    private static async Task<bool> IsMinorAsync(IIdentityApi identity, ITenancyApi tenancy, Guid gymId, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var profile = await identity.GetProfileAsync(userId, cancellationToken);
        if (profile is null)
        {
            return false;
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById((await tenancy.GetGymByIdAsync(gymId, cancellationToken))?.DefaultTimeZone ?? "Europe/Skopje");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        return WaiverRules.AgeOn(profile.DateOfBirth, today) < WaiverRules.AdultAge;
    }

    private static async Task<string?> StoreSignatureAsync(IFileStorage files, Guid gymId, Guid signedId, string who, SignatureDto? signature, CancellationToken cancellationToken)
    {
        if (signature is null)
        {
            return null;
        }

        var name = $"{gymId}/{signedId}-{who}.svg";
        var svg = SignWaiverValidator.ToDrawn(signature).ToSvg();
        await files.WriteAsync(SignaturesContainer, name, System.Text.Encoding.UTF8.GetBytes(svg), "image/svg+xml", cancellationToken);
        return name;
    }
}
