using LiftArena.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.SharedKernel.Persistence;

/// <summary>
/// Base class for every module's DbContext. Each module owns one schema (tenancy, billing, ...) and its own migrations;
/// the database conventions from docs/diagrams/erd.md are applied here once, so modules can't drift apart.
/// </summary>
public abstract class ModuleDbContext(DbContextOptions options) : DbContext(options)
{
    /// <summary>The module's Postgres schema, e.g. "tenancy".</summary>
    protected abstract string Schema { get; }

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

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(t => typeof(Entity).IsAssignableFrom(t.ClrType)).ToList())
        {
            var entity = modelBuilder.Entity(entityType.ClrType);

            // IDs are UUID v7 created in code (Entity.Id), so the database never generates them.
            entity.Property(nameof(Entity.Id)).ValueGeneratedNever();
            entity.Ignore(nameof(Entity.DomainEvents));

            // Money → two columns, e.g. price_amount bigint (minor units) + price_currency char(3). Mapped here so no
            // module can store money as numeric/float by accident.
            foreach (var property in entityType.ClrType.GetProperties().Where(p => p.PropertyType == typeof(Money)))
            {
                entity.ComplexProperty(typeof(Money), property.Name, money =>
                {
                    money.Property(nameof(Money.Amount));
                    money.Property(nameof(Money.Currency)).HasMaxLength(3).IsFixedLength();
                });
            }

            // Optimistic concurrency: Version maps to Postgres's built-in xmin column, which changes on every update.
            // Saving a row that someone else changed in the meantime throws DbUpdateConcurrencyException (→ 409/412).
            if (typeof(IVersioned).IsAssignableFrom(entityType.ClrType))
            {
                entity.Property(nameof(IVersioned.Version)).IsRowVersion();
            }
        }
    }
}
