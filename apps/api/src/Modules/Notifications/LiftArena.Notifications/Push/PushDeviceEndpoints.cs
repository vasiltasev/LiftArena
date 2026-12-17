using FluentValidation;
using LiftArena.Notifications.Persistence;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Notifications.Push;

internal sealed record RegisterPushDeviceRequest(string Token, string Platform);

internal sealed class RegisterPushDeviceValidator : AbstractValidator<RegisterPushDeviceRequest>
{
    public RegisterPushDeviceValidator()
    {
        RuleFor(r => r.Token).Must(t => t is { Length: > 10 and <= 200 } && t.StartsWith("ExponentPushToken[", StringComparison.Ordinal)).WithErrorCode("notifications.push_token_invalid");
        RuleFor(r => r.Platform).Must(p => p is "ios" or "android").WithErrorCode("notifications.push_token_invalid");
    }
}

internal sealed record PushDeviceResponse(Guid Id);

/// <summary>The phone tells us where to push (#168): one row per token, moved to whoever signs in on that phone.</summary>
internal static class PushDeviceEndpoints
{
    public static void Map(RouteGroupBuilder me)
    {
        me.MapPost("/push-devices", RegisterAsync).WithName("RegisterPushDevice").WithTags("Notifications")
            .WithSummary("Register this phone's Expo push token for me").WithValidation<RegisterPushDeviceRequest>();
        me.MapDelete("/push-devices/{id:guid}", RemoveAsync).WithName("RemovePushDevice").WithTags("Notifications")
            .WithSummary("Stop pushing to this phone (signing out)");
    }

    private static async Task<Ok<PushDeviceResponse>> RegisterAsync(
        RegisterPushDeviceRequest request, ICurrentUser user, NotificationsDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var me = user.UserId!.Value;
        var now = clock.GetUtcNow();
        var device = await db.PushDevices.FirstOrDefaultAsync(d => d.Token == request.Token, cancellationToken);
        if (device is null)
        {
            device = PushDevice.Register(me, request.Token, request.Platform, now);
            db.PushDevices.Add(device);
        }
        else
        {
            device.Seen(me, request.Platform, now);
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(new PushDeviceResponse(device.Id));
    }

    private static async Task<NoContent> RemoveAsync(Guid id, ICurrentUser user, NotificationsDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var me = user.UserId!.Value;
        if (await db.PushDevices.FirstOrDefaultAsync(d => d.Id == id && d.UserId == me, cancellationToken) is { } device)
        {
            device.Disable(clock.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
        }

        return TypedResults.NoContent(); // someone else's (or unknown) device: nothing to do, nothing revealed
    }
}
