using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Domain.Nodes;

public sealed class RepairOperation
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid BlockId { get; set; }

    public Guid SourceNodeId { get; set; }

    public Guid DestinationNodeId { get; set; }

    public RepairStatus Status { get; set; } = RepairStatus.Pending;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public string? Error { get; set; }

    public Files.Block? Block { get; set; }

    public StorageNode? SourceNode { get; set; }

    public StorageNode? DestinationNode { get; set; }
}
