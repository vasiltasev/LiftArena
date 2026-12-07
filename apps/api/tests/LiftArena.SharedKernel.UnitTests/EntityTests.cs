using LiftArena.SharedKernel.Domain;

namespace LiftArena.SharedKernel.UnitTests;

public sealed class EntityTests
{
    [Fact]
    public void New_entities_get_a_version_7_uuid()
    {
        var entity = new TestEntity();

        entity.Id.Version.ShouldBe(7);
    }

    [Fact]
    public void Ids_created_later_sort_after_earlier_ones()
    {
        var first = new TestEntity();
        Thread.Sleep(2); // UUID v7 orders by millisecond timestamp
        var second = new TestEntity();

        string.CompareOrdinal(first.Id.ToString(), second.Id.ToString()).ShouldBeLessThan(0);
    }

    [Fact]
    public void Raised_events_are_collected_until_cleared()
    {
        var entity = new TestEntity();

        entity.DoSomething();
        entity.DomainEvents.Count.ShouldBe(1);

        entity.ClearDomainEvents();
        entity.DomainEvents.ShouldBeEmpty();
    }

    private sealed class TestEntity : Entity
    {
        public void DoSomething() => Raise(new SomethingHappened(DateTimeOffset.UnixEpoch));
    }

    private sealed record SomethingHappened(DateTimeOffset OccurredAt) : IDomainEvent;
}
