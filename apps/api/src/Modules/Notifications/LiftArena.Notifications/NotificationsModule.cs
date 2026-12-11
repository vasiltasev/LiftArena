using LiftArena.Notifications.Contracts;
using LiftArena.Notifications.Development;
using LiftArena.Notifications.Email;
using LiftArena.Notifications.Email.Sending;
using LiftArena.Notifications.Persistence;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Hosting;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Persistence;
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

    /// <summary>Development-only pages (email previews). The host calls this only in Development.</summary>
    public static IEndpointRouteBuilder MapNotificationsDevelopmentEndpoints(this IEndpointRouteBuilder app)
    {
        EmailPreviews.Map(app);
        return app;
    }
}
