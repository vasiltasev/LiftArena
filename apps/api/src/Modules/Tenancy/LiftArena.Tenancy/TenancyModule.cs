using FluentValidation;
using Microsoft.AspNetCore.Http;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using LiftArena.Tenancy.Features;
using LiftArena.Tenancy.Features.GetMyGymAccess;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Features.GetPublicGym;
using LiftArena.Tenancy.Features.Staff;
using LiftArena.Tenancy.Features.TenantResolution;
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
        services.AddDomainEventHandler<UserDeleted, LeaveGymsOfDeletedUser>();
        services.AddDomainEventHandler<StaffInvited, SendStaffInvitationEmail>();
        services.AddDomainEventHandler<TrialEndingSoon, SendTrialReminderEmail>();
        services.AddSingleton<InvitationTokens>();
        services.AddOptions<WebLinkOptions>().BindConfiguration("Auth"); // shares Auth:WebBaseUrl with Identity
        services.AddMemoryCache();
        services.AddSingleton<TenantAccessCache>();
        services.AddValidatorsFromAssembly(typeof(TenancyModule).Assembly, includeInternalTypes: true);
        return services;
    }

    public static ApiGroups MapTenancyEndpoints(this ApiGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

        // Every endpoint under /gyms/{gymId}, from any module, passes the tenant check first. Group filters apply to
        // all endpoints in the group, including ones other modules map later.
        groups.Gym.AddEndpointFilter<TenantResolutionFilter>();

        GetPublicGymEndpoint.Map(groups.Public);
        CreateGymEndpoints.Map(groups.Gyms);
        JoinGymEndpoint.Map(groups.Gyms);
        DiscoveryEndpoint.Map(groups.Public);
        GymDetailsEndpoints.Map(groups.Gym);
        OnboardingEndpoints.Map(groups.Gym);
        SettingsEndpoints.Map(groups.Gym);
        StaffEndpoints.Map(groups.Gym);
        StaffProfileEndpoints.Map(groups.Gym);
        MemberEndpoints.Map(groups.Gym);
        InvitationEndpoints.Map(groups.Gym);
        AcceptInvitationEndpoints.Map(groups.Invitations);
        GetMyGymAccessEndpoint.Map(groups.Gym);
        LocationEndpoints.Map(groups.Gym);
        BrandingEndpoints.Map(groups.Gym);
        BrandingImageEndpoints.Map(groups.Gym);
        GetMyGymsEndpoint.Map(groups.Me);
        return groups;
    }
}
