using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Domain.Files;

public sealed class BlockReplica
{
    public Guid BlockId { get; set; }

    public Guid StorageNodeId { get; set; }

    public ReplicaState State { get; set; } = ReplicaState.Copying;

    public DateTimeOffset? VerifiedAt { get; set; }

    public Block? Block { get; set; }

    public Nodes.StorageNode? StorageNode { get; set; }

    public void MarkHealthy(DateTimeOffset now)
    {
        State = ReplicaState.Healthy;
        VerifiedAt = now;
    }

    public void MarkSuspected()
    {
        if (State == ReplicaState.Copying)
        {
            return;
        }

        State = ReplicaState.Suspected;
    }

    public void MarkMissing()
    {
        if (State == ReplicaState.Copying)
        {
            return;
        }

        State = ReplicaState.Missing;
    }
}
