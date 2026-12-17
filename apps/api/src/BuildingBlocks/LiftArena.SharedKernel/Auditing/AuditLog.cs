using System.Text.Json;
using System.Text.Json.Serialization;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.SharedKernel.Auditing;

/// <summary>What an endpoint tells the audit log; gym, who, when and from where are filled in by <see cref="IAuditLog"/>.</summary>
/// <param name="Before">The changed fields before (any object, stored as JSON); null for something new.</param>
/// <param name="After">The changed fields after; null for something removed.</param>
public sealed record AuditRecord(
    string Action,
    string EntityType,
    Guid? EntityId,
    object? Before = null,
    object? After = null,
    string? Reason = null,
    Guid? LocationId = null,
    Guid? SubjectGymUserId = null,
    bool OwnerOnly = false);

/// <summary>
/// Writes audit log entries (#182). <see cref="Record"/> only adds the entry to the module's own DbContext; the
/// module's next SaveChanges writes it in the same transaction as the change it describes, so there is never a refund
/// without its entry, or an entry for a refund that was rolled back (the same idea as the outbox, ADR 0004).
/// </summary>
public interface IAuditLog
{
    /// <param name="db">The module's DbContext; it must map the audit table (ModuleDbContext.WritesAuditLog).</param>
    void Record(DbContext db, AuditRecord record);
}

internal sealed class AuditLog(ITenantContext tenant, ICurrentUser currentUser, IHttpContextAccessor http, TimeProvider clock) : IAuditLog
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public void Record(DbContext db, AuditRecord record)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(record);

        var gymId = tenant.GymId ?? throw new InvalidOperationException("Audit entries belong to a gym; no gym is selected.");
        db.Add(new AuditLogEntry
        {
            GymId = gymId,
            LocationId = record.LocationId,
            ActorUserId = currentUser.UserId,
            ActorGymUserId = tenant.GymUserId,
            SubjectGymUserId = record.SubjectGymUserId,
            Action = record.Action,
            EntityType = record.EntityType,
            EntityId = record.EntityId,
            Before = record.Before is null ? null : JsonSerializer.Serialize(record.Before, Json),
            After = record.After is null ? null : JsonSerializer.Serialize(record.After, Json),
            Reason = string.IsNullOrWhiteSpace(record.Reason) ? null : record.Reason.Trim(),
            IpAddress = http.HttpContext?.Connection.RemoteIpAddress?.ToString(),
            OccurredAt = clock.GetUtcNow(),
            OwnerOnly = record.OwnerOnly,
        });
    }
}

/// <summary>The one audit table, <c>audit.audit_log_entries</c>, mapped into every module DbContext that writes to it.</summary>
public static class AuditModel
{
    public const string Schema = "audit";
    public const string Table = "audit_log_entries";

    /// <param name="ownsTable">
    /// True only for the Audit module, whose migrations create the table. The other modules map the same table so their
    /// SaveChanges can insert into it, but leave it out of their migrations.
    /// </param>
    internal static void Configure(ModelBuilder modelBuilder, bool ownsTable)
    {
        modelBuilder.Entity<AuditLogEntry>(entry =>
        {
            entry.ToTable(Table, Schema, table =>
            {
                if (!ownsTable)
                {
                    table.ExcludeFromMigrations();
                }
            });
            entry.HasKey(e => e.Id);
            entry.Property(e => e.Id).ValueGeneratedNever();
            entry.Property(e => e.Action).HasMaxLength(100);
            entry.Property(e => e.EntityType).HasMaxLength(100);
            entry.Property(e => e.Before).HasColumnType("jsonb");
            entry.Property(e => e.After).HasColumnType("jsonb");
            entry.Property(e => e.Reason).HasMaxLength(500);
            entry.Property(e => e.IpAddress).HasMaxLength(64);

            // The audit page: a gym's newest entries first (UUID v7 ids are time-ordered, so the id is the cursor).
            entry.HasIndex(e => new { e.GymId, e.Id });
        });
    }
}
