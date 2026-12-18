using LiftArena.Analytics.Contracts;
using LiftArena.Analytics.Features;
using LiftArena.Analytics.Persistence;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Web;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.Analytics;

/// <summary>The Analytics module's only public entry points (#189).</summary>
public static class AnalyticsModule
{
    public static IServiceCollection AddAnalyticsModule(this IServiceCollection services)
    {
        services.AddModuleDbContext<AnalyticsDbContext>(AnalyticsDbContext.SchemaName);
        services.AddScoped<StatsBuilder>();
        services.AddScoped<AnalyticsApi>();
        services.AddScoped<IAnalyticsApi>(sp => sp.GetRequiredService<AnalyticsApi>());
        return services;
    }

    public static ApiGroups MapAnalyticsEndpoints(this ApiGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        AnalyticsEndpoints.Map(groups.Gym);
        return groups;
    }
}
