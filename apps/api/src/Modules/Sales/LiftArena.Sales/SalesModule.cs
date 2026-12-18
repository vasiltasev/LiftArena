using FluentValidation;
using LiftArena.Sales.Features;
using LiftArena.Sales.Persistence;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Web;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.Sales;

/// <summary>The Sales module's only public entry points (#50–#52).</summary>
public static class SalesModule
{
    public static IServiceCollection AddSalesModule(this IServiceCollection services)
    {
        services.AddModuleDbContext<SalesDbContext>(SalesDbContext.SchemaName);
        services.AddScoped<Contracts.ISalesApi, SalesApi>();
        services.AddValidatorsFromAssembly(typeof(SalesModule).Assembly, includeInternalTypes: true);
        return services;
    }

    public static ApiGroups MapSalesEndpoints(this ApiGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ProductEndpoints.Map(groups.Gym);
        SaleEndpoints.Map(groups.Gym);
        return groups;
    }
}
