using System.Linq.Expressions;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.SharedKernel.Persistence;

/// <summary>
/// Base class for every module's DbContext. Each module owns one schema (tenancy, billing, ...) and its own migrations;
/// the database conventions from docs/diagrams/erd.md are applied here once, so modules can't drift apart.
/// </summary>
public abstract class ModuleDbContext(DbContextOptions options, ITenantContext tenant) : DbContext(options)
{
    /// <summary>
    /// The current request's gym, read by the tenant query filters. EF re-reads this property for every query, so the
    /// cached model works for all tenants.
    /// </summary>
    public Guid? CurrentGymId => tenant.GymId;

    /// <summary>The module's Postgres schema, e.g. "tenancy".</summary>
    protected abstract string Schema { get; }

    /// <summary>
    /// Modules that record audited actions (#182) map the shared <c>audit.audit_log_entries</c> table, so the entry is
    /// saved by the same SaveChanges as the change itself. Off by default: modules without audited actions don't see it.
    /// </summary>
    protected virtual bool WritesAuditLog => false;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        // Enums as text ('Active'), never numbers: readable in SQL and safe when enum members are reordered.
        configurationBuilder.Properties<Enum>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(GetType().Assembly); // one DbContext per module assembly

        // Every module gets its own outbox, outbox consumer and inbox tables in its own schema (ADR 0004), so its
        // events are saved in the same transaction as its data.
        MessagingModel.Configure(modelBuilder);

        if (WritesAuditLog)
        {
            AuditModel.Configure(modelBuilder, ownsTable: Schema == AuditModel.Schema);
        }

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().ToList())
        {
            // Layer 1 of tenant isolation (ADR 0002): WHERE gym_id = @CurrentGymId on every query. With no gym selected
            // the filter matches nothing, so a missing tenant shows no data rather than everyone's.
            if (typeof(ITenantScoped).IsAssignableFrom(entityType.ClrType))
            {
                modelBuilder.Entity(entityType.ClrType).HasQueryFilter(TenantFilter(entityType.ClrType));
            }

            // Optimistic concurrency: Version maps to Postgres's built-in xmin column, which changes on every update.
            // Saving a row that someone else changed in the meantime throws DbUpdateConcurrencyException (→ 412).
            // For every entity type, not only Entity subclasses: 1:1 config rows (branding, settings) derive from Audited.
            if (typeof(IVersioned).IsAssignableFrom(entityType.ClrType))
            {
                modelBuilder.Entity(entityType.ClrType).Property(nameof(IVersioned.Version)).IsRowVersion();
            }
        }

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(t => typeof(Entity).IsAssignableFrom(t.ClrType)).ToList())
        {
            var entity = modelBuilder.Entity(entityType.ClrType);

            // IDs are UUID v7 created in code (Entity.Id), so the database never generates them.
            entity.Property(nameof(Entity.Id)).ValueGeneratedNever();
            entity.Ignore(nameof(Entity.DomainEvents));

            // Money → two columns, e.g. price_amount bigint (minor units) + price_currency char(3). Mapped here so no
            // module can store money as numeric/float by accident.
            // Read-only Money (computed, e.g. "what can still be refunded") isn't stored.
            foreach (var property in entityType.ClrType.GetProperties().Where(p => p.PropertyType == typeof(Money) && p.CanWrite))
            {
                entity.ComplexProperty(typeof(Money), property.Name, money =>
                {
                    money.Property(nameof(Money.Amount));
                    money.Property(nameof(Money.Currency)).HasMaxLength(3).IsFixedLength();
                });
            }
        }
    }

    // e => (Guid?)e.GymId == this.CurrentGymId, built per entity type.
    private LambdaExpression TenantFilter(Type entityType)
    {
        var entity = Expression.Parameter(entityType, "e");
        var gymId = Expression.Convert(Expression.Property(entity, nameof(ITenantScoped.GymId)), typeof(Guid?));
        var current = Expression.Property(Expression.Constant(this), nameof(CurrentGymId));
        return Expression.Lambda(Expression.Equal(gymId, current), entity);
    }
}
