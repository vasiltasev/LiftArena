using LiftArena.Audit.Features;
using LiftArena.Audit.Persistence;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Web;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.Audit;

/// <summary>The Audit module's only public entry points (#182).</summary>
public static class AuditModule
{
    public static IServiceCollection AddAuditModule(this IServiceCollection services)
    {
        services.AddModuleDbContext<AuditDbContext>(AuditModel.Schema);
        return services;
    }

    public static ApiGroups MapAuditEndpoints(this ApiGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        AuditLogEndpoints.Map(groups.Gym);
        return groups;
    }
}
