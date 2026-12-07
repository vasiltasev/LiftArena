namespace LiftArena.SharedKernel.Tenancy;

/// <summary>
/// A row that belongs to one gym (child tables included). Gets an EF query filter automatically, and its table needs
/// a row-level security policy (<c>migrationBuilder.EnableTenantIsolation</c>); tests fail if one is missing.
/// </summary>
public interface ITenantScoped
{
    Guid GymId { get; }
}

/// <summary>
/// A row that deliberately belongs to no single gym: the gym itself, people, system tables. Every entity must be
/// either this or <see cref="ITenantScoped"/>, so nobody can forget to decide.
/// </summary>
public interface INotTenantScoped;
