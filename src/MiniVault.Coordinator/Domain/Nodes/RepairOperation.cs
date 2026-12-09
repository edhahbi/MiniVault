using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Domain.Nodes;

public sealed class RepairOperation
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid BlockId { get; set; }

    public Guid SourceNodeId { get; set; }

    public Guid DestinationNodeId { get; set; }

    public RepairStatus Status { get; private set; } = RepairStatus.Pending;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public string? Error { get; set; }

    public Files.Block? Block { get; set; }

    public StorageNode? SourceNode { get; set; }

    public StorageNode? DestinationNode { get; set; }

    public void StartCopying()
    {
        if (Status != RepairStatus.Pending)
        {
            throw new InvalidStateTransitionException(nameof(RepairOperation), Id, Status, RepairStatus.Copying);
        }

        Status = RepairStatus.Copying;
    }

    public void MarkCompleted(DateTimeOffset now)
    {
        if (Status != RepairStatus.Copying)
        {
            throw new InvalidStateTransitionException(nameof(RepairOperation), Id, Status, RepairStatus.Completed);
        }

        Status = RepairStatus.Completed;
        CompletedAt = now;
    }

    public void MarkFailed(string error, DateTimeOffset now)
    {
        if (Status != RepairStatus.Copying)
        {
            throw new InvalidStateTransitionException(nameof(RepairOperation), Id, Status, RepairStatus.Failed);
        }

        Status = RepairStatus.Failed;
        CompletedAt = now;
        Error = error.Length <= 1024 ? error : error[..1024];
    }
}