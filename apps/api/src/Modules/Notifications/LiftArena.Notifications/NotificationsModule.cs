using FluentValidation;
using LiftArena.Notifications.Contracts;
using LiftArena.Notifications.Development;
using LiftArena.Notifications.Email;
using LiftArena.Notifications.Email.Sending;
using LiftArena.Notifications.Persistence;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Hosting;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LiftArena.Notifications;

/// <summary>
/// Notifications: email in Phase 1 (#18); in-app, push, quiet hours and preferences in Phase 3 (no SMS: removed 2026-12-11). Other modules use
/// <see cref="IEmailService"/> from their outbox handlers.
/// </summary>
public static class NotificationsModule
{
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services)
    {
        services.AddModuleDbContext<NotificationsDbContext>(NotificationsDbContext.SchemaName);
        services.AddLocalization();
        services.AddHttpContextAccessor();
        services.AddSingleton<EmailRenderer>();
        services.AddScoped<IEmailService, EmailService>();
        services.AddDomainEventHandler<UserDeleted, ForgetDeletedUser>();

        // In-app notifications (#164): one handler class for every event that tells someone something.
        services.AddScoped<InApp.NotificationWriter>();
        services.AddScoped<InApp.EmailDeliveries>();
        services.AddScoped<Push.PushDeliveries>();
        services.AddOptions<Push.PushOptions>().BindConfiguration(Push.PushOptions.Section);
        services.AddHttpClient<Push.ExpoPushClient>((sp, http) =>
        {
            http.BaseAddress = new Uri("https://exp.host/--/api/v2/");
            http.Timeout = TimeSpan.FromSeconds(15);
            if (sp.GetRequiredService<IOptions<Push.PushOptions>>().Value.AccessToken is { Length: > 0 } token)
            {
                http.DefaultRequestHeaders.Authorization = new("Bearer", token);
            }
        });
        services.AddOptions<InApp.NotificationLinkOptions>().BindConfiguration("Auth");
        services.AddValidatorsFromAssembly(typeof(NotificationsModule).Assembly, includeInternalTypes: true);
        services.AddScoped<INotificationsApi, NotificationsApi>();
        services.AddDomainEventHandler<Scheduling.Contracts.ClassBooked, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Scheduling.Contracts.BookingCancelled, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Scheduling.Contracts.WaitlistPromoted, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Scheduling.Contracts.SpotOpenToClaim, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Scheduling.Contracts.ClassCancelled, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Scheduling.Contracts.MinimumGroupChecked, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Scheduling.Contracts.AppointmentRequested, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Scheduling.Contracts.AppointmentConfirmed, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Scheduling.Contracts.AppointmentDeclined, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Scheduling.Contracts.AppointmentExpired, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Scheduling.Contracts.AppointmentCancelled, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Scheduling.Contracts.MemberBlockedFromBooking, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Billing.Contracts.TrainerChangeScheduled, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Billing.Contracts.TrainerChangeCancelled, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Billing.Contracts.TrainerReassigned, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Scheduling.Contracts.ClassStartingSoon, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Scheduling.Contracts.AppointmentStartingSoon, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Billing.Contracts.MemberPaymentFailed, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Billing.Contracts.MembershipExpiringSoon, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Billing.Contracts.GracePeriodEnding, InApp.NotifyAboutEvents>();
        services.AddDomainEventHandler<Tenancy.Contracts.PlatformPaymentFailed, InApp.NotifyAboutEvents>();

        // Real-time (#169): one hub, hints published by outbox handlers.
        services.AddSignalR();
        services.AddDomainEventHandler<CheckIn.Contracts.CheckedIn, Live.LiveHints>();
        services.AddDomainEventHandler<Sales.Contracts.LowStockReached, InApp.NotifyAboutLowStock>(); // #50
        services.AddScoped<Announcements.AudienceEngine>(); // #187
        services.AddScoped<Announcements.AnnouncementSender>();
        services.AddDomainEventHandler<Messaging.Contracts.MessageSent, InApp.NotifyAboutMessages>(); // #185
        services.AddDomainEventHandler<Messaging.Contracts.MessageSent, Live.MessageHints>();
        services.AddDomainEventHandler<Messaging.Contracts.MessagesRead, Live.MessageHints>();
        services.AddDomainEventHandler<Scheduling.Contracts.ClassBooked, Live.LiveHints>();
        services.AddDomainEventHandler<Scheduling.Contracts.BookingCancelled, Live.LiveHints>();
        services.AddDomainEventHandler<Scheduling.Contracts.WaitlistPromoted, Live.LiveHints>();
        services.AddDomainEventHandler<Scheduling.Contracts.ClassCancelled, Live.LiveHints>();
        services.AddDomainEventHandler<Scheduling.Contracts.SpotOpenToClaim, Live.LiveHints>();
        services.AddDomainEventHandler<Scheduling.Contracts.AppointmentRequested, Live.LiveHints>();
        services.AddDomainEventHandler<Scheduling.Contracts.AppointmentConfirmed, Live.LiveHints>();
        services.AddDomainEventHandler<Scheduling.Contracts.AppointmentDeclined, Live.LiveHints>();
        services.AddDomainEventHandler<Scheduling.Contracts.AppointmentExpired, Live.LiveHints>();
        services.AddDomainEventHandler<Scheduling.Contracts.AppointmentCancelled, Live.LiveHints>();

        // Options pattern with validation at startup: [Required] / [EmailAddress] plus EmailOptions.Validate.
        var email = services.AddOptions<EmailOptions>()
            .BindConfiguration(EmailOptions.Section)
            .ValidateDataAnnotations();
        if (!BuildTime.IsGeneratingOpenApiDocument)
        {
            email.ValidateOnStart();
        }

        // Typed HttpClient for Brevo, configured once here; IHttpClientFactory pools its connections.
        services.AddHttpClient<BrevoEmailSender>((sp, http) =>
        {
            var brevo = sp.GetRequiredService<IOptions<EmailOptions>>().Value.Brevo;
            http.BaseAddress = brevo.BaseUrl;
            http.DefaultRequestHeaders.Add("api-key", brevo.ApiKey);
            http.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddTransient<SmtpEmailSender>();

        // The provider is chosen by configuration (Email:Provider): Mailpit locally, Brevo in Azure.
        services.AddTransient<IEmailSender>(sp => sp.GetRequiredService<IOptions<EmailOptions>>().Value.Provider switch
        {
            EmailProvider.Brevo => sp.GetRequiredService<BrevoEmailSender>(),
            _ => sp.GetRequiredService<SmtpEmailSender>(),
        });

        return services;
    }

    public static ApiGroups MapNotificationsEndpoints(this ApiGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        InApp.NotificationEndpoints.Map(groups.Me);
        Announcements.AnnouncementEndpoints.Map(groups.Gym);
        InApp.PreferenceEndpoints.Map(groups.Me);
        Push.PushDeviceEndpoints.Map(groups.Me);
        return groups;
    }

    /// <summary>The live hub (#169): <c>/hubs/live</c>. Sign-in by JWT (query string for WebSockets) or a kiosk token.</summary>
    public static IEndpointRouteBuilder MapLiveHub(this IEndpointRouteBuilder app)
    {
        app.MapHub<Live.LiveHub>("/hubs/live");
        return app;
    }

    /// <summary>Development-only pages (email previews). The host calls this only in Development.</summary>
    public static IEndpointRouteBuilder MapNotificationsDevelopmentEndpoints(this IEndpointRouteBuilder app)
    {
        EmailPreviews.Map(app);
        return app;
    }
}
