namespace MiniVault.Coordinator.Domain;

/// <summary>A state change that the entity's state machine (DATA_MODEL.md §3–§7) does not allow.</summary>
public sealed class InvalidStateTransitionException(string entity, Guid id, object from, object to)
    : InvalidOperationException($"{entity} {id} cannot move from {from} to {to}.")
{
    public string Entity { get; } = entity;

    public object From { get; } = from;

    public object To { get; } = to;
}