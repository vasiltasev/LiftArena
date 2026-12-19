using LiftArena.Host.Jobs;
using LiftArena.Host.Platform;
using LiftArena.Host.Storage;
using LiftArena.Host.Persistence;
using LiftArena.Host.Worker;
using LiftArena.Identity;
using LiftArena.Billing;
using LiftArena.CheckIn;
using LiftArena.Notifications;
using LiftArena.Waivers;
using LiftArena.Audit;
using LiftArena.Training;
using LiftArena.Messaging;
using LiftArena.Sales;
using LiftArena.Analytics;
using LiftArena.Scheduling;
using LiftArena.Tenancy;
using Serilog;

// Logs startup problems before configuration is loaded; replaced by the configured logger below.
Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    var mode = HostModes.Read(builder.Configuration);
    DevelopmentSecrets.EnsureNoneOutsideDevelopment(builder.Configuration, builder.Environment);

    builder.AddObservability();
    builder.Services.AddApiPlatform();
    builder.Services.AddRateLimitingPlatform(builder.Configuration);
    builder.Services.AddProxyHeaders(builder.Configuration);
    builder.Services.AddAuthenticationPlatform();
    builder.Services.AddWorker();
    builder.Services.AddDatabase(mode);
    builder.Services.AddBackgroundWork(mode, builder.Configuration);
    builder.Services.AddFileStorage(mode);
    builder.Services.AddJobsDashboardPolicy();

    // Modules: each registers its own services.
    builder.Services.AddIdentityModule();
    builder.Services.AddTenancyModule();
    builder.Services.AddNotificationsModule();
    builder.Services.AddBillingModule();
    builder.Services.AddWaiversModule();
    builder.Services.AddSchedulingModule();
    builder.Services.AddCheckInModule();
    builder.Services.AddAuditModule();
    builder.Services.AddTrainingModule();
    builder.Services.AddMessagingModule();
    builder.Services.AddSalesModule();
    builder.Services.AddAnalyticsModule();

    var app = builder.Build();

    if (mode == HostMode.Worker)
    {
        // Same services, no web server: run whatever is due and exit (Azure Container Apps Job).
        return await app.Services.GetRequiredService<WorkerRunner>().RunDueWorkAsync(app.Lifetime.ApplicationStopping);
    }

    if (mode == HostMode.Migrate)
    {
        // The API never changes the schema on startup; this one-off run does, before the new version goes live.
        return await app.Services.GetRequiredService<MigrationRunner>().RunAsync(app.Lifetime.ApplicationStopping);
    }

    if (mode == HostMode.Demo)
    {
        return await app.Services.GetRequiredService<LiftArena.Host.Demo.DemoSeeder>().RunAsync(app.Lifetime.ApplicationStopping);
    }

    app.UseApiPlatform();

    // Modules: each adds its endpoints to the shared route groups.
    app.MapApiGroups()
        .MapIdentityEndpoints()
        .MapTenancyEndpoints()
        .MapBillingEndpoints()
        .MapWaiversEndpoints()
        .MapSchedulingEndpoints()
        .MapCheckInEndpoints()
        .MapNotificationsEndpoints()
        .MapAuditEndpoints()
        .MapTrainingEndpoints()
        .MapMessagingEndpoints()
        .MapSalesEndpoints()
        .MapAnalyticsEndpoints()
        .MapJobsDashboardLink()
        .MapMessagingAdmin();

    app.MapLiveHub();
    app.MapJobsDashboard();

    if (app.Environment.IsDevelopment())
    {
        app.MapNotificationsDevelopmentEndpoints(); // /dev/emails: template previews
    }

    await app.RunAsync();
    return 0;
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "LiftArena host stopped because of an unhandled exception");
    return 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}

/// <summary>Visible to integration tests (WebApplicationFactory&lt;Program&gt;).</summary>
public partial class Program;
