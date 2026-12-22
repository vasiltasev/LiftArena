using Azure.Monitor.OpenTelemetry.AspNetCore;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Observability;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Formatting.Compact;

namespace LiftArena.Host.Platform;

/// <summary>Structured logs (Serilog) and traces + metrics (OpenTelemetry).</summary>
public static class Observability
{
    public static WebApplicationBuilder AddObservability(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var isDevelopment = builder.Environment.IsDevelopment();

        // Serilog writes the console; its events are also passed on to the logging providers (writeToProviders), of
        // which only OpenTelemetry's is left, so logs reach Application Insights / the dashboard next to their traces.
        builder.Logging.ClearProviders();
        builder.Services.AddSerilog(writeToProviders: true, configureLogger: (services, logger) =>
        {
            logger
                .ReadFrom.Configuration(builder.Configuration)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext();

            // Readable lines locally; one JSON object per line in containers, so log queries can filter by field.
            if (isDevelopment)
            {
                logger.WriteTo.Console();
            }
            else
            {
                logger.WriteTo.Console(new RenderedCompactJsonFormatter());
            }
        });

        var openTelemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("liftarena-api"))
            .WithTracing(tracing => tracing
                .AddSource(MessagingTelemetry.Source.Name) // outbox / inbox handling, continuing the request's trace
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation())
            .WithMetrics(metrics => metrics
                .AddMeter(AppMetrics.MeterName) // parked messages, refused webhooks, job runs: what the alerts watch (#209)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation());

        // Export only when somewhere to send to is configured: Application Insights in Azure (its connection string,
        // from Key Vault), or any OTLP endpoint (the local Aspire dashboard, docker compose --profile telemetry).
        // Both send traces, metrics and logs; one at a time, so nothing is exported twice.
        if (!string.IsNullOrWhiteSpace(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
        {
            openTelemetry.UseAzureMonitor();
        }
        else if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            openTelemetry.UseOtlpExporter();
        }

        return builder;
    }
}
