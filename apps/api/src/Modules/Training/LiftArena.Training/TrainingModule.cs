using FluentValidation;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Web;
using LiftArena.Training.Contracts;
using LiftArena.Training.Features;
using LiftArena.Training.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.Training;

/// <summary>The Training module's only public entry points (#183).</summary>
public static class TrainingModule
{
    public static IServiceCollection AddTrainingModule(this IServiceCollection services)
    {
        services.AddModuleDbContext<TrainingDbContext>(TrainingDbContext.SchemaName);
        services.AddScoped<Logbook>();
        services.AddScoped<Trainer>();
        services.AddScoped<ITrainingApi, TrainingApi>();
        services.AddDomainEventHandler<UserDeleted, DeleteTrainingData>();
        services.AddValidatorsFromAssembly(typeof(TrainingModule).Assembly, includeInternalTypes: true);
        return services;
    }

    public static ApiGroups MapTrainingEndpoints(this ApiGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        TrainingEndpoints.MapMine(groups.Me);
        TrainingEndpoints.MapTrainer(groups.Gym);
        return groups;
    }
}
