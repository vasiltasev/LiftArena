namespace LiftArena.SharedKernel.Persistence;

/// <summary>Who is making the current request. Filled from the JWT once login exists (#19).</summary>
public interface ICurrentUser
{
    Guid? UserId { get; }
}

/// <summary>Until authentication exists, and for background work: nobody.</summary>
internal sealed class AnonymousCurrentUser : ICurrentUser
{
    public Guid? UserId => null;
}
