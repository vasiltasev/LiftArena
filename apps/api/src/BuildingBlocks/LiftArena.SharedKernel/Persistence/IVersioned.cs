namespace LiftArena.SharedKernel.Persistence;

/// <summary>
/// An entity that is edited through forms (settings, offers, schedules, branding). <see cref="Version"/> is Postgres's
/// xmin, sent to clients as the ETag; an update with an old ETag is refused instead of silently overwriting.
/// </summary>
public interface IVersioned
{
    uint Version { get; }
}
