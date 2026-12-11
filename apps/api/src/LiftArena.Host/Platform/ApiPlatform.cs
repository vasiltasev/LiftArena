using LiftArena.SharedKernel.Authorization;
using System.Text.Json.Serialization;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using Serilog;

namespace LiftArena.Host.Platform;

/// <summary>Cross-cutting HTTP setup shared by every module: JSON, errors, OpenAPI, health checks, route groups.</summary>
public static class ApiPlatform
{
    public static IServiceCollection AddApiPlatform(this IServiceCollection services)
    {
        // One clock for the whole app; tests replace it with a fake to control "now".
        services.AddSingleton(TimeProvider.System);

        // Enums travel as strings ("Trial"), never numbers, so clients don't depend on enum order.
        // Numbers must be JSON numbers: the web default also accepts "42" as a string, which makes the OpenAPI document
        // (and so the generated TypeScript types) say "number | string" everywhere.
        services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
            o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
        });

        // Every error response is RFC 7807 ProblemDetails with a machine-readable code. ASP.NET adds the traceId,
        // so a user's error report can be matched to the request's logs and trace.
        services.AddProblemDetails(o => o.CustomizeProblemDetails = context =>
            context.ProblemDetails.Extensions.TryAdd("code", DefaultCode(context.ProblemDetails.Status)));

        services.AddOpenApi(o =>
        {
            o.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = "LiftArena API";
                document.Info.Version = "v1";
                return Task.CompletedTask;
            });

            // Tenant endpoints get {gymId} from the route group, and the tenant filter reads it, so handlers usually don't
            // bind it and ASP.NET wouldn't document it. Declare it on every such operation so the document stays valid
            // and generated clients take gymId as an argument.
            o.AddOperationTransformer((operation, context, _) =>
            {
                var route = context.Description.RelativePath ?? string.Empty;
                var declared = operation.Parameters?.Any(p => p.Name == "gymId") ?? false;
                if (route.Contains("{gymId", StringComparison.Ordinal) && !declared)
                {
                    operation.Parameters ??= [];
                    operation.Parameters.Insert(0, new OpenApiParameter
                    {
                        Name = "gymId",
                        In = ParameterLocation.Path,
                        Required = true,
                        Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
                    });
                }

                return Task.CompletedTask;
            });
        });

        // Checks tagged "ready" (database, ...) are registered next to the part they check (see AddDatabase).
        services.AddHealthChecks();

        return services;
    }

    public static WebApplication UseApiPlatform(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseProxyHeaders(); // the client's IP behind Azure's ingress (off locally)
        app.UseExceptionHandler(); // unhandled exceptions → 500 ProblemDetails, no stack trace to the client
        app.UseStatusCodePages(); // empty 404 / 405 responses → ProblemDetails too
        app.UseSerilogRequestLogging();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter(); // after routing (WebApplication adds it first), so per-endpoint policies apply

        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi(); // /openapi/v1.json
            app.MapScalarApiReference(); // /scalar: interactive API docs
        }

        // Liveness: the process answers. Readiness: its dependencies answer too.
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

        return app;
    }

    /// <summary>Creates the route groups from docs/api-design.md once; modules add endpoints to them.</summary>
    public static ApiGroups MapApiGroups(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");

        // Rate limits are added to these groups later. The gym group needs a signed-in user; the Tenancy module adds the
        // tenant check (is this user part of this gym?) to the same group.
        return new ApiGroups(
            Auth: api.MapGroup("/auth").WithTags("Auth"),
            Public: api.MapGroup("/public").WithTags("Public"),
            Me: api.MapGroup("/me").WithTags("Me"),
            Gyms: api.MapGroup("/gyms").WithTags("Gym").RequireAuthorization(),
            Gym: api.MapGroup("/gyms/{gymId:guid}").WithTags("Gym").RequireAuthorization(),
            Kiosk: api.MapGroup("/kiosk").WithTags("Kiosk"),
            Admin: api.MapGroup("/admin").WithTags("Admin").RequireAuthorization(AuthorizationPolicies.PlatformAdmin),
            Invitations: api.MapGroup("/invitations").WithTags("Invitations"),
            Webhooks: api.MapGroup("/webhooks").WithTags("Webhooks").ExcludeFromDescription());
    }

    private static string DefaultCode(int? status) => status switch
    {
        StatusCodes.Status400BadRequest => "common.bad_request",
        StatusCodes.Status401Unauthorized => "common.unauthorized",
        StatusCodes.Status403Forbidden => "common.forbidden",
        StatusCodes.Status404NotFound => "common.not_found",
        StatusCodes.Status405MethodNotAllowed => "common.method_not_allowed",
        StatusCodes.Status429TooManyRequests => "common.too_many_requests",
        _ => "common.unexpected_error",
    };
}
