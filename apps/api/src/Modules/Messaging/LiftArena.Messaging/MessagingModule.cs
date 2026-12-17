using FluentValidation;
using LiftArena.Identity.Contracts;
using LiftArena.Messaging.Features;
using LiftArena.Messaging.Persistence;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.Messaging;

/// <summary>The Messaging module's only public entry points (#185).</summary>
public static class MessagingModule
{
    public static IServiceCollection AddMessagingModule(this IServiceCollection services)
    {
        services.AddModuleDbContext<MessagingDbContext>(MessagingDbContext.SchemaName);
        services.AddDomainEventHandler<UserDeleted, EmptyMessagesOfDeletedUser>();
        services.AddValidatorsFromAssembly(typeof(MessagingModule).Assembly, includeInternalTypes: true);
        return services;
    }

    public static ApiGroups MapMessagingEndpoints(this ApiGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        MessagingEndpoints.Map(groups.Gym);
        return groups;
    }
}

/// <summary>
/// Account deleted (#185): the person's messages are emptied and marked deleted in every gym; the conversations stay for
/// the other side, without the text.
/// </summary>
internal sealed class EmptyMessagesOfDeletedUser(MessagingDbContext db, TenantContext tenant, IServiceScopeFactory scopes, TimeProvider clock)
    : IDomainEventHandler<UserDeleted>
{
    public async Task HandleAsync(UserDeleted domainEvent, CancellationToken cancellationToken)
    {
        // Read across gyms through the "own rows" policy (acting as the person), then write gym by gym.
        tenant.ActAs(domainEvent.UserId);
        var gymIds = await db.Messages.IgnoreQueryFilters().Where(m => m.SenderUserId == domainEvent.UserId)
            .Select(m => m.GymId).Distinct().ToListAsync(cancellationToken);
        var now = clock.GetUtcNow();
        foreach (var gymId in gymIds)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
            var gymDb = scope.ServiceProvider.GetRequiredService<MessagingDbContext>();
            await gymDb.Messages.Where(m => m.SenderUserId == domainEvent.UserId)
                .ExecuteUpdateAsync(m => m.SetProperty(x => x.Body, "").SetProperty(x => x.DeletedAt, now), cancellationToken);
            await gymDb.Conversations.Where(c => c.LastMessagePreview != null)
                .Where(c => gymDb.Messages.Any(m => m.ConversationId == c.Id && m.SenderUserId == domainEvent.UserId))
                .ExecuteUpdateAsync(c => c.SetProperty(x => x.LastMessagePreview, (string?)null), cancellationToken);
        }
    }
}
