namespace LiftArena.SharedKernel.Domain;

/// <summary>
/// The stable name an event is stored under in the outbox, e.g. "tenancy.gym_created". Stored messages are found by
/// this name, not by the C# class name, so renaming or moving a class never breaks messages already in the database.
/// Every <see cref="IDomainEvent"/> needs one; saving an event without it fails.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class EventNameAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}
