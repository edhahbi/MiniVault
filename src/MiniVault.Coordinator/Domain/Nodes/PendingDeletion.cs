namespace MiniVault.Coordinator.Domain.Nodes;

/// <summary>A replica deletion that still needs to be delivered to a node.</summary>
public sealed class PendingDeletion
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid BlockId { get; set; }

    public Guid StorageNodeId { get; set; }

    public int Attempts { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? LastAttemptAt { get; set; }

    public string? Error { get; set; }

    public StorageNode? StorageNode { get; set; }
}
