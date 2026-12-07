using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Application.Replication;

public sealed record ReplicaLocation(
    Guid NodeId,
    string Host,
    int TcpPort,
    ReplicaState State,
    NodeStatus NodeStatus);

public sealed record UnderReplicatedBlock(
    Guid BlockId,
    Guid FileId,
    string FilePath,
    int Index,
    int Size,
    int HealthyReplicas,
    int RequiredReplicas,
    IReadOnlyList<ReplicaLocation> Replicas);
