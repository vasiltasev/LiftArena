using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Audit.Persistence;

/// <summary>
/// The audit schema. Its migrations create <c>audit.audit_log_entries</c> (mapped by SharedKernel's AuditModel) and
/// give the app role INSERT + SELECT only.
/// </summary>
internal sealed class AuditDbContext(DbContextOptions<AuditDbContext> options, ITenantContext tenant) : ModuleDbContext(options, tenant)
{
    public DbSet<AuditLogEntry> Entries => Set<AuditLogEntry>();

    protected override string Schema => AuditModel.Schema;

    protected override bool WritesAuditLog => true;
}
