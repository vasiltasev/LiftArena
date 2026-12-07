using System.Collections.Frozen;
using System.Reflection;
using LiftArena.SharedKernel.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace LiftArena.SharedKernel.Messaging;

/// <summary>Maps stored event names ("tenancy.gym_created") to C# types and back, for every registered assembly.</summary>
public sealed class EventTypeRegistry
{
    private readonly FrozenDictionary<string, Type> _types;

    public EventTypeRegistry(IOptions<EventTypeOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var types = new Dictionary<string, Type>(StringComparer.Ordinal);

        foreach (var type in options.Value.Assemblies.Distinct().SelectMany(EventTypesIn))
        {
            var name = NameOf(type);
            if (types.TryGetValue(name, out var existing) && existing != type)
            {
                throw new InvalidOperationException($"Event name '{name}' is used by both {existing.FullName} and {type.FullName}.");
            }

            types[name] = type;
        }

        _types = types.ToFrozenDictionary(StringComparer.Ordinal);
    }

    public Type? Find(string name) => _types.GetValueOrDefault(name);

    public static string NameOf(Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        return eventType.GetCustomAttribute<EventNameAttribute>()?.Name
            ?? throw new InvalidOperationException(
                $"{eventType.FullName} needs [EventName(\"module.something_happened\")] to be stored in the outbox.");
    }

    private static IEnumerable<Type> EventTypesIn(Assembly assembly) =>
        assembly.GetTypes().Where(t => t is { IsAbstract: false, IsInterface: false } && typeof(IDomainEvent).IsAssignableFrom(t));
}

public sealed class EventTypeOptions
{
    public List<Assembly> Assemblies { get; } = [];
}

public static class EventTypeRegistration
{
    /// <summary>Makes the events defined in an assembly readable from the outbox.</summary>
    public static IServiceCollection AddEventTypes(this IServiceCollection services, Assembly assembly)
    {
        services.TryAddSingleton<EventTypeRegistry>();
        services.Configure<EventTypeOptions>(options => options.Assemblies.Add(assembly));
        return services;
    }
}
