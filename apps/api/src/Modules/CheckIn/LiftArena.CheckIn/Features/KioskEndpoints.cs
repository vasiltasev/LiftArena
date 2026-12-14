using FluentValidation;
using LiftArena.Billing.Contracts;
using LiftArena.CheckIn.Domain;
using LiftArena.CheckIn.Persistence;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LiftArena.CheckIn.Features;

internal sealed record RegisterKioskRequest(string Name, Guid LocationId, Guid? ServiceId);

internal sealed record KioskResponse(
    Guid Id, string Name, Guid LocationId, Guid? ServiceId, bool IsPaired, DateTimeOffset? PairedAt, DateTimeOffset? LastSeenAt, DateTimeOffset? RevokedAt)
{
    public static KioskResponse From(CheckInDevice d) => new(d.Id, d.Name, d.LocationId, d.ServiceId, d.TokenHash is not null, d.PairedAt, d.LastSeenAt, d.RevokedAt);
}

internal sealed record PairingCodeResponse(string Code, DateTimeOffset ExpiresAt);

internal sealed record RegisteredKioskResponse(KioskResponse Kiosk, PairingCodeResponse Pairing);

internal sealed record PairKioskRequest(string Code);

/// <param name="Token">Keep it on the tablet; send it as "Authorization: Kiosk {token}". Shown once.</param>
internal sealed record PairedKioskResponse(string Token, KioskInfo Kiosk);

internal sealed record KioskInfo(Guid DeviceId, string DeviceName, Guid GymId, string GymSlug, string GymName);

internal sealed record KioskScanRequest(string Code);

internal sealed class RegisterKioskValidator : AbstractValidator<RegisterKioskRequest>
{
    public RegisterKioskValidator() =>
        RuleFor(r => r.Name).NotEmpty().WithErrorCode("common.required").MaximumLength(100).WithErrorCode("common.too_long");
}

/// <summary>
/// Kiosks (#42). In the dashboard, an Owner or Manager registers a tablet (name, location, optionally which Access service it
/// checks) and gets a 6-digit pairing code; typed on the tablet, it becomes a device token. The tablet then scans
/// members on its own: no staff login, same rules as the front desk (CheckInGate), recorded with the device.
/// </summary>
internal static class KioskEndpoints
{
    private static readonly Error KioskNotFound = Error.NotFound("checkin.kiosk_not_found", "No such kiosk at this gym.");
    private static readonly Error PairingCodeInvalid = Error.NotFound("checkin.pairing_code_invalid", "This pairing code is wrong or has expired.");
    private static readonly Error ServiceInvalid = Error.Validation("checkin.service_invalid", "Choose one of the gym's access services.");
    private static readonly Error LocationNotFound = Error.NotFound("tenancy.location_not_found", "No such location at this gym.");

    public static void Map(RouteGroupBuilder gym, RouteGroupBuilder kiosk)
    {
        gym.MapGet("/devices", ListAsync).WithName("ListKiosks").WithTags("Kiosks")
            .WithSummary("Kiosks at the caller's locations").RequirePermission(Permissions.KiosksManage);
        gym.MapPost("/devices", RegisterAsync).WithName("RegisterKiosk").WithTags("Kiosks")
            .WithSummary("Register a kiosk; returns a 6-digit pairing code (10 minutes)").RequirePermission(Permissions.KiosksManage)
            .WithValidation<RegisterKioskRequest>().ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapPost("/devices/{id:guid}/pairing-code", NewCodeAsync).WithName("NewKioskPairingCode").WithTags("Kiosks")
            .WithSummary("A new pairing code (e.g. the tablet was reset)").RequirePermission(Permissions.KiosksManage)
            .ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapDelete("/devices/{id:guid}", RevokeAsync).WithName("RevokeKiosk").WithTags("Kiosks")
            .WithSummary("Revoke a kiosk: its token stops working at once").RequirePermission(Permissions.KiosksManage)
            .ProducesProblem(StatusCodes.Status404NotFound);

        kiosk.MapPost("/pair", PairAsync).WithName("PairKiosk")
            .WithSummary("Exchange a pairing code for the kiosk's device token").RequireRateLimiting(RateLimitPolicies.KioskPair)
            .ProducesProblem(StatusCodes.Status404NotFound);
        kiosk.MapGet("/me", MeAsync).WithName("GetKiosk")
            .WithSummary("Which gym and kiosk this token belongs to (401 once revoked)").AddEndpointFilter<KioskDeviceFilter>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);
        kiosk.MapPost("/scan", ScanAsync).WithName("KioskScan")
            .WithSummary("A member scans their QR code at the kiosk").AddEndpointFilter<KioskDeviceFilter>()
            .RequireRateLimiting(RateLimitPolicies.Scan).ProducesProblem(StatusCodes.Status401Unauthorized);
    }

    private static async Task<Ok<IReadOnlyList<KioskResponse>>> ListAsync(ITenantContext tenant, CheckInDbContext db, CancellationToken cancellationToken)
    {
        var devices = await db.Devices.OrderBy(d => d.Name).ToListAsync(cancellationToken);
        return TypedResults.Ok<IReadOnlyList<KioskResponse>>(devices.Where(d => tenant.CanActAt(d.LocationId)).Select(KioskResponse.From).ToList());
    }

    private static async Task<Results<Created<RegisteredKioskResponse>, ProblemHttpResult>> RegisterAsync(
        RegisterKioskRequest request, ITenantContext tenant, ITenancyApi tenancy, IBillingApi billing, CheckInDbContext db, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!(await tenancy.GetActiveLocationIdsAsync(tenant.GymId!.Value, cancellationToken)).Contains(request.LocationId))
        {
            return LocationNotFound.ToProblem();
        }

        if (!tenant.CanActAt(request.LocationId))
        {
            return AccessErrors.Forbidden.ToProblem();
        }

        // An entrance (Access service) or a facility door such as the sauna (#127).
        if (request.ServiceId is { } serviceId
            && !(await billing.GetServicesAsync(cancellationToken)).Any(s => s.Id == serviceId && s.IsActive && s.Kind is "Access" or "Facility"))
        {
            return ServiceInvalid.ToProblem();
        }

        var device = CheckInDevice.Register(tenant.GymId!.Value, request.LocationId, request.ServiceId, request.Name);
        db.Devices.Add(device);
        var pairing = await NewPairingCodeAsync(db, device, clock, cancellationToken);
        return TypedResults.Created($"/api/v1/gyms/{device.GymId}/devices/{device.Id}", new RegisteredKioskResponse(KioskResponse.From(device), pairing));
    }

    private static async Task<Results<Ok<PairingCodeResponse>, ProblemHttpResult>> NewCodeAsync(
        Guid id, ITenantContext tenant, CheckInDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await db.Devices.FirstOrDefaultAsync(d => d.Id == id && d.RevokedAt == null, cancellationToken) is not { } device || !tenant.CanActAt(device.LocationId))
        {
            return KioskNotFound.ToProblem();
        }

        return TypedResults.Ok(await NewPairingCodeAsync(db, device, clock, cancellationToken));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> RevokeAsync(
        Guid id, ITenantContext tenant, CheckInDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await db.Devices.FirstOrDefaultAsync(d => d.Id == id && d.RevokedAt == null, cancellationToken) is not { } device || !tenant.CanActAt(device.LocationId))
        {
            return KioskNotFound.ToProblem();
        }

        device.Revoke(clock.GetUtcNow());
        await db.PairingCodes.Where(c => c.DeviceId == device.Id).ExecuteDeleteAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<PairedKioskResponse>, ProblemHttpResult>> PairAsync(
        PairKioskRequest request, TenantContext tenant, ITenancyApi tenancy, CheckInDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var hash = CheckInDevice.Hash((request.Code ?? string.Empty).Trim());
        if (await db.PairingCodes.FirstOrDefaultAsync(c => c.CodeHash == hash, cancellationToken) is not { } pairing || pairing.ExpiresAt < now)
        {
            return PairingCodeInvalid.ToProblem();
        }

        tenant.SelectGym(pairing.DeviceGymId); // from here on, row-level security shows only this gym's rows
        if (await db.Devices.FirstOrDefaultAsync(d => d.Id == pairing.DeviceId && d.RevokedAt == null, cancellationToken) is not { } device
            || await tenancy.GetGymByIdAsync(device.GymId, cancellationToken) is not { } gym)
        {
            return PairingCodeInvalid.ToProblem();
        }

        var token = device.Pair(now); // a re-paired tablet replaces the old token
        db.PairingCodes.Remove(pairing);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(new PairedKioskResponse(token, new KioskInfo(device.Id, device.Name, gym.Id, gym.Slug, gym.Name)));
    }

    private static async Task<Results<Ok<KioskInfo>, ProblemHttpResult>> MeAsync(HttpContext http, ITenancyApi tenancy, CancellationToken cancellationToken)
    {
        var device = KioskDeviceFilter.Device(http);
        var gym = await tenancy.GetGymByIdAsync(device.GymId, cancellationToken);
        return TypedResults.Ok(new KioskInfo(device.Id, device.Name, device.GymId, gym!.Slug, gym.Name));
    }

    private static async Task<Results<Ok<CheckInResponse>, ProblemHttpResult>> ScanAsync(
        KioskScanRequest request, HttpContext http, CheckInGate gate, ITenancyApi tenancy, IIdentityApi identity, CancellationToken cancellationToken)
    {
        var device = KioskDeviceFilter.Device(http);
        var scan = await gate.ScanAsync(request.Code ?? string.Empty, new Attempt(CheckInMethod.QrKiosk, device.LocationId, device.ServiceId, null, device.Id), cancellationToken);
        return TypedResults.Ok(await CheckInViews.ScanAsync(device.GymId, scan, tenancy, identity, cancellationToken));
    }

    /// <summary>A fresh code for the device; older codes of the same device stop working. Retries the rare collision.</summary>
    private static async Task<PairingCodeResponse> NewPairingCodeAsync(CheckInDbContext db, CheckInDevice device, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await db.PairingCodes.Where(c => c.DeviceId == device.Id || c.ExpiresAt < now).ExecuteDeleteAsync(cancellationToken);
        for (var attempt = 0; ; attempt++)
        {
            var (row, code) = KioskPairingCode.Create(device, now);
            db.PairingCodes.Add(row);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return new PairingCodeResponse(code, row.ExpiresAt);
            }
            catch (DbUpdateException ex) when (attempt < 5 && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                db.Entry(row).State = EntityState.Detached; // another device holds this code right now: draw again
            }
        }
    }
}

/// <summary>
/// Authenticates a kiosk (#42): "Authorization: Kiosk gymId.deviceId.secret". The gym part selects the tenant first, so
/// the device is looked up under row-level security; the secret is compared with the stored hash in constant time.
/// Revoked or unknown → 401 checkin.kiosk_unauthorized. Updates "last seen" at most once a minute.
/// </summary>
internal sealed class KioskDeviceFilter(TenantContext tenant, CheckInDbContext db, TimeProvider clock) : IEndpointFilter
{
    private static readonly object ItemKey = new(); // a private object: no other code can read or overwrite the entry
    private static readonly Error Unauthorized = Error.Unauthorized("checkin.kiosk_unauthorized", "This kiosk isn't paired or was revoked. Pair it again.");

    public static CheckInDevice Device(HttpContext http) => (CheckInDevice)http.Items[ItemKey]!;

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var header = context.HttpContext.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Kiosk ", StringComparison.Ordinal) ? header["Kiosk ".Length..].Trim() : null;
        if (CheckInDevice.ParseToken(token) is not { } parts)
        {
            return Unauthorized.ToProblem();
        }

        tenant.SelectGym(parts.GymId);
        var device = await db.Devices.FirstOrDefaultAsync(d => d.Id == parts.DeviceId, context.HttpContext.RequestAborted);
        if (device is null || !device.Accepts(parts.Secret))
        {
            return Unauthorized.ToProblem();
        }

        var now = clock.GetUtcNow();
        if (device.LastSeenAt is null || now - device.LastSeenAt > TimeSpan.FromMinutes(1))
        {
            device.Seen(now);
            await db.SaveChangesAsync(context.HttpContext.RequestAborted);
        }

        context.HttpContext.Items[ItemKey] = device;
        return await next(context);
    }
}
