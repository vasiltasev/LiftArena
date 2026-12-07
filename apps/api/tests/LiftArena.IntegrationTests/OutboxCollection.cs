namespace LiftArena.IntegrationTests;

/// <summary>
/// Test classes that drain the real modules' outboxes run one after another: run in parallel, one class's processor
/// could deliver another class's messages (e.g. an email to the wrong fake sender).
/// </summary>
[CollectionDefinition(Name)]
public sealed class OutboxCollection
{
    public const string Name = "Real outboxes";
}
