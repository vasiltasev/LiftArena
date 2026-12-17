using FluentValidation;
using LiftArena.Notifications.Domain;
using LiftArena.Notifications.Persistence;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Notifications.InApp;

/// <param name="Channels">The channels this category uses besides the inbox, each on or off.</param>
internal sealed record PreferenceResponse(NotificationCategory Category, IReadOnlyList<ChannelPreference> Channels);

internal sealed record ChannelPreference(NotificationChannel Channel, bool Enabled);

internal sealed record PreferenceChange(NotificationCategory Category, NotificationChannel Channel, bool Enabled);

internal sealed record SetPreferencesRequest(IReadOnlyList<PreferenceChange> Changes);

internal sealed class SetPreferencesValidator : AbstractValidator<SetPreferencesRequest>
{
    public SetPreferencesValidator() =>
        RuleForEach(r => r.Changes).Must(c => NotificationRules.Categories.TryGetValue(c.Category, out var rule) && rule.CanTurnOff && NotificationRules.Channels(c.Category).Contains(c.Channel))
            .WithErrorCode(PreferenceEndpoints.NotChangeable);
}

/// <summary>
/// The person's notification settings (#165), across gyms: only categories that may be turned off, each with the
/// channels it uses. The always-sent ones (class cancelled, payment failed…) aren't listed and can't be changed.
/// </summary>
internal static class PreferenceEndpoints
{
    public const string NotChangeable = "notifications.preference_not_changeable";

    public static void Map(RouteGroupBuilder me)
    {
        me.MapGet("/notification-preferences", GetAsync).WithName("GetMyNotificationPreferences").WithTags("Notifications")
            .WithSummary("My notification settings: the categories I may turn off, per channel");
        me.MapPut("/notification-preferences", SetAsync).WithName("SetMyNotificationPreferences").WithTags("Notifications")
            .WithSummary("Turn channels of categories on or off").WithValidation<SetPreferencesRequest>();
    }

    private static async Task<Ok<List<PreferenceResponse>>> GetAsync(ICurrentUser user, NotificationsDbContext db, CancellationToken cancellationToken) =>
        TypedResults.Ok(await ListAsync(db, user.UserId ?? Guid.Empty, cancellationToken));

    private static async Task<Ok<List<PreferenceResponse>>> SetAsync(SetPreferencesRequest request, ICurrentUser user, NotificationsDbContext db, CancellationToken cancellationToken)
    {
        var me = user.UserId ?? Guid.Empty;
        var saved = await db.Preferences.Where(p => p.UserId == me).ToListAsync(cancellationToken);
        foreach (var change in request.Changes)
        {
            var row = saved.FirstOrDefault(p => p.Category == change.Category && p.Channel == change.Channel);
            if (row is null)
            {
                row = NotificationPreference.For(me, change.Category, change.Channel);
                db.Preferences.Add(row);
                saved.Add(row);
            }

            row.Set(change.Enabled);
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ListAsync(db, me, cancellationToken));
    }

    private static async Task<List<PreferenceResponse>> ListAsync(NotificationsDbContext db, Guid me, CancellationToken cancellationToken)
    {
        var off = await db.Preferences.Where(p => p.UserId == me && !p.Enabled).Select(p => new { p.Category, p.Channel }).ToListAsync(cancellationToken);
        return [.. NotificationRules.Categories.Where(c => c.Value.CanTurnOff).Select(c => new PreferenceResponse(
            c.Key, [.. NotificationRules.Channels(c.Key).Select(ch => new ChannelPreference(ch, !off.Any(o => o.Category == c.Key && o.Channel == ch)))]))];
    }
}
