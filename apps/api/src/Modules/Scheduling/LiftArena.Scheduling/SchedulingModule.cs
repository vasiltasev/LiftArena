using FluentValidation;
using LiftArena.Scheduling.Contracts;
using LiftArena.Scheduling.Features;
using LiftArena.Scheduling.Persistence;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Web;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.Scheduling;

/// <summary>The Scheduling module's only public entry points (Phase 2, from #120).</summary>
public static class SchedulingModule
{
    public static IServiceCollection AddSchedulingModule(this IServiceCollection services)
    {
        services.AddModuleDbContext<SchedulingDbContext>(SchedulingDbContext.SchemaName);
        services.AddScoped<ISchedulingApi, SchedulingApi>();
        services.AddDomainEventHandler<CheckIn.Contracts.CheckedIn, MarkAttendedOnCheckIn>();
        services.AddValidatorsFromAssembly(typeof(SchedulingModule).Assembly, includeInternalTypes: true);
        return services;
    }

    public static ApiGroups MapSchedulingEndpoints(this ApiGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        SpaceEndpoints.Map(groups.Gym);
        ClassTypeEndpoints.Map(groups.Gym);
        ClassTypeImageEndpoints.Map(groups.Gym);
        StaffSchedulingEndpoints.Map(groups.Gym);
        ClassEndpoints.Map(groups.Gym);
        BookingEndpoints.Map(groups.Gym);
        Waitlist.Map(groups.Gym);
        Attendance.Map(groups.Gym);
        AppointmentEndpoints.Map(groups.Gym);
        AppointmentSeriesEndpoints.Map(groups.Gym);
        FacilityEndpoints.Map(groups.Gym);
        return groups;
    }
}
