using LiftArena.SharedKernel.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.SharedKernel.Messaging;

/// <summary>
/// Reacts to an event after the change that raised it was committed (delivered by the outbox dispatcher, ADR 0004).
/// Runs in its own DI scope with the event's gym as the tenant, so module DbContexts and row-level security work as in
/// a request. Delivery is at least once: a handler may see the same event again after a crash, so it must be safe to
/// repeat (e.g. a unique key per event + user + channel for notifications).
/// </summary>
public interface IDomainEventHandler<in TEvent>
    where TEvent : IDomainEvent
{
    Task HandleAsync(TEvent domainEvent, CancellationToken cancellationToken);
}

public static class DomainEventHandlerRegistration
{
    /// <summary>Subscribes a handler to an event. Any module may subscribe to events from another module's Contracts.</summary>
    public static IServiceCollection AddDomainEventHandler<TEvent, THandler>(this IServiceCollection services)
        where TEvent : IDomainEvent
        where THandler : class, IDomainEventHandler<TEvent>
    {
        services.AddScoped<IDomainEventHandler<TEvent>, THandler>();
        services.AddEventTypes(typeof(TEvent).Assembly);
        return services;
    }
}
