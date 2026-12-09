using FluentValidation;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Web;
using LiftArena.Waivers.Contracts;
using LiftArena.Waivers.Domain;
using LiftArena.Waivers.Features;
using LiftArena.Waivers.Pdf;
using LiftArena.Waivers.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.Waivers;

/// <summary>The Waivers module's only public entry points (#39).</summary>
public static class WaiversModule
{
    public static IServiceCollection AddWaiversModule(this IServiceCollection services)
    {
        // QuestPDF's free Community license (organizations under USD 1M yearly revenue); set once, before any PDF is made.
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

        services.AddModuleDbContext<WaiversDbContext>(WaiversDbContext.SchemaName);
        services.AddScoped<IWaiversApi, WaiversApi>();
        services.AddDomainEventHandler<WaiverSigned, SendSignedWaiver>();
        services.AddValidatorsFromAssembly(typeof(WaiversModule).Assembly, includeInternalTypes: true);
        return services;
    }

    public static ApiGroups MapWaiversEndpoints(this ApiGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        WaiverEndpoints.Map(groups.Gym);
        return groups;
    }
}
