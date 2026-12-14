using FluentValidation;
using LiftArena.CheckIn.Domain;
using LiftArena.CheckIn.Features;
using LiftArena.CheckIn.Persistence;
using LiftArena.SharedKernel.Hosting;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Web;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.CheckIn;

/// <summary>The CheckIn module's only public entry points (#40–#43).</summary>
public static class CheckInModule
{
    public static IServiceCollection AddCheckInModule(this IServiceCollection services)
    {
        var options = services.AddOptions<CheckInOptions>().BindConfiguration(CheckInOptions.Section).ValidateDataAnnotations();
        if (!BuildTime.IsGeneratingOpenApiDocument)
        {
            options.ValidateOnStart(); // no master key = no check-in: stop at boot, not at the first scan
        }

        services.AddModuleDbContext<CheckInDbContext>(CheckInDbContext.SchemaName);
        services.AddScoped<CheckInGate>();
        services.AddScoped<Contracts.ICheckInApi, CheckInApi>();
        services.AddValidatorsFromAssembly(typeof(CheckInModule).Assembly, includeInternalTypes: true);
        return services;
    }

    public static ApiGroups MapCheckInEndpoints(this ApiGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        CredentialEndpoints.Map(groups.Gym);
        CheckInEndpoints.Map(groups.Gym);
        KioskEndpoints.Map(groups.Gym, groups.Kiosk);
        TimeClockEndpoints.Map(groups.Gym);
        return groups;
    }
}
