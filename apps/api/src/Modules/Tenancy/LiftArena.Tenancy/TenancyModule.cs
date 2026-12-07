using FluentValidation;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using LiftArena.Tenancy.Features.GetPublicGym;
using LiftArena.Tenancy.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.Tenancy;

/// <summary>
/// The module's only public entry points: register its services, and add its endpoints to the API groups.
/// Every module has one of these, so the host's Program.cs reads like a table of contents.
/// </summary>
public static class TenancyModule
{
    public static IServiceCollection AddTenancyModule(this IServiceCollection services)
    {
        services.AddModuleDbContext<TenancyDbContext>(TenancyDbContext.SchemaName);
        services.AddScoped<IDevelopmentSeeder, TenancyDevelopmentSeeder>();
        services.AddScoped<ITenancyApi, TenancyApi>();
        services.AddScoped<GetPublicGymHandler>();
        services.AddValidatorsFromAssembly(typeof(TenancyModule).Assembly, includeInternalTypes: true);
        return services;
    }

    public static ApiGroups MapTenancyEndpoints(this ApiGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

        GetPublicGymEndpoint.Map(groups.Public);
        return groups;
    }
}
