using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Domain.Files;

public sealed class BlockReplica
{
    public Guid BlockId { get; set; }

    public Guid StorageNodeId { get; set; }

    public ReplicaState State { get; private set; } = ReplicaState.Copying;

    public DateTimeOffset? VerifiedAt { get; set; }

    public Block? Block { get; set; }

    public Nodes.StorageNode? StorageNode { get; set; }

    /// <summary>
    /// Copying → Healthy (commit, repair), Suspected → Healthy (node healthy again),
    /// Missing → Healthy (node re-registered with the block). Healthy → Healthy re-verifies.
    /// </summary>
    public void MarkHealthy(DateTimeOffset now)
    {
        State = ReplicaState.Healthy;
        VerifiedAt = now;
    }

    /// <summary>Healthy → Suspected when the node becomes Suspect. Suspected → Suspected is a no-op.</summary>
    public void MarkSuspected()
    {
        if (State is not (ReplicaState.Healthy or ReplicaState.Suspected))
        {
            throw new InvalidStateTransitionException(nameof(BlockReplica), BlockId, State, ReplicaState.Suspected);
        }

        State = ReplicaState.Suspected;
    }

    /// <summary>
    /// Healthy or Suspected → Missing (node offline, or the block is absent from its inventory).
    /// Missing → Missing is a no-op. A Copying replica is never marked missing: the upload or
    /// repair that owns it decides its fate.
    /// </summary>
    public void MarkMissing()
    {
        if (State == ReplicaState.Copying)
        {
            throw new InvalidStateTransitionException(nameof(BlockReplica), BlockId, State, ReplicaState.Missing);
        }

        State = ReplicaState.Missing;
    }
}