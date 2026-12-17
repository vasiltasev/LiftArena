using System.Reflection;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace LiftArena.SharedKernel.Persistence;

public static class PersistenceRegistration
{
    /// <summary>
    /// Registers a module's DbContext on the shared <see cref="NpgsqlDataSource"/> (one connection pool for all
    /// modules, registered by the host). Migrations history lives in the module's own schema.
    /// </summary>
    public static IServiceCollection AddModuleDbContext<TContext>(this IServiceCollection services, string schema)
        where TContext : ModuleDbContext
    {
        services.TryAddScoped<ICurrentUser, AnonymousCurrentUser>();
        services.TryAddScoped<AuditInterceptor>();
        services.TryAddScoped<TenantConnectionInterceptor>();
        services.TryAddScoped<OutboxInterceptor>();
        services.TryAddScoped<TenantContext>();
        services.TryAddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddHttpContextAccessor();
        services.TryAddScoped<IAuditLog, AuditLog>();

        services.AddDbContext<TContext>((sp, options) => options
            .UseNpgsql(
                sp.GetRequiredService<NpgsqlDataSource>(),
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", schema))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(
                sp.GetRequiredService<AuditInterceptor>(),
                sp.GetRequiredService<OutboxInterceptor>(),
                sp.GetRequiredService<TenantConnectionInterceptor>()));

        // Events this module raises may be defined in the module itself or in its (or another module's) Contracts.
        var assembly = typeof(TContext).Assembly;
        services.AddEventTypes(assembly);
        foreach (var referenced in assembly.GetReferencedAssemblies().Where(a => a.Name?.StartsWith("LiftArena.", StringComparison.Ordinal) == true))
        {
            services.AddEventTypes(Assembly.Load(referenced));
        }

        services.AddSingleton<IModuleDatabase>(new ModuleDatabase<TContext>(schema));
        return services;
    }
}
