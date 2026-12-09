using LiftArena.CheckIn.Domain;
using LiftArena.CheckIn.Persistence;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace LiftArena.CheckIn.Features;

/// <param name="Secret">base64url; the phone keeps it in SecureStore and makes codes offline. Never stored on the server.</param>
/// <param name="ServerTime">The phone stores its clock's difference to this, so a wrong phone clock still makes valid codes.</param>
internal sealed record CredentialResponse(Guid GymUserId, int Version, string Secret, int WindowSeconds, string Purpose, DateTimeOffset ServerTime);

/// <summary>
/// The QR credential (#40, ADR 0006): the phone fetches its secret once per gym (and again after a reset) and then makes
/// a new code every 30 seconds without a connection. "Reset" bumps the version: a lost phone's codes stop working.
/// </summary>
internal static class CredentialEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/me/checkin-credential", GetAsync).WithName("GetMyCheckInCredential").WithTags("Check-in")
            .WithSummary("My QR secret at this gym (keep it in secure storage)").RequirePermission(Permissions.OwnCheckInCode);

        gym.MapPost("/me/checkin-credential/reset", ResetMineAsync).WithName("ResetMyCheckInCredential").WithTags("Check-in")
            .WithSummary("New QR secret: codes from the old one stop working (lost phone)").RequirePermission(Permissions.OwnCheckInCode);

        gym.MapPost("/members/{gymUserId:guid}/checkin-credential/reset", ResetMemberAsync).WithName("ResetMemberCheckInCredential").WithTags("Check-in")
            .WithSummary("Reset a member's QR code at the desk (lost phone)").RequirePermission(Permissions.CheckInsScan)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Ok<CredentialResponse>> GetAsync(
        ITenantContext tenant, CheckInDbContext db, IOptions<CheckInOptions> options, TimeProvider clock, CancellationToken cancellationToken)
    {
        var credential = await GetOrIssueAsync(db, tenant.GymId!.Value, tenant.GymUserId!.Value, cancellationToken);
        return TypedResults.Ok(Response(credential, options.Value, clock));
    }

    private static async Task<Ok<CredentialResponse>> ResetMineAsync(
        ITenantContext tenant, CheckInDbContext db, IOptions<CheckInOptions> options, TimeProvider clock, CancellationToken cancellationToken)
    {
        var credential = await GetOrIssueAsync(db, tenant.GymId!.Value, tenant.GymUserId!.Value, cancellationToken);
        credential.Reset();
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(Response(credential, options.Value, clock));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ResetMemberAsync(
        Guid gymUserId, ITenantContext tenant, CheckInDbContext db, ITenancyApi tenancy, CancellationToken cancellationToken)
    {
        if (await tenancy.GetGymUserAsync(tenant.GymId!.Value, gymUserId, cancellationToken) is null)
        {
            return Error.NotFound("tenancy.member_not_found", "No such member at this gym.").ToProblem();
        }

        var credential = await GetOrIssueAsync(db, tenant.GymId!.Value, gymUserId, cancellationToken);
        credential.Reset();
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    internal static async Task<CheckInCredential> GetOrIssueAsync(CheckInDbContext db, Guid gymId, Guid gymUserId, CancellationToken cancellationToken)
    {
        if (await db.Credentials.FirstOrDefaultAsync(c => c.GymUserId == gymUserId, cancellationToken) is { } existing)
        {
            return existing;
        }

        var issued = CheckInCredential.Issue(gymId, gymUserId);
        db.Credentials.Add(issued);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return issued;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear(); // two first requests at once: use the row the other one created
            return await db.Credentials.SingleAsync(c => c.GymUserId == gymUserId, cancellationToken);
        }
    }

    private static CredentialResponse Response(CheckInCredential credential, CheckInOptions options, TimeProvider clock) => new(
        credential.GymUserId, credential.CredentialVersion,
        WebEncoders.Base64UrlEncode(QrCodes.Secret(options.MasterKeyBytes, credential.GymUserId, credential.CredentialVersion)),
        QrCodes.WindowSeconds, QrCodes.Letter(CodePurpose.Entry), clock.GetUtcNow());
}
