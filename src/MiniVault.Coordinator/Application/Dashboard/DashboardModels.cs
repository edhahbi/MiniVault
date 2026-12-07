using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Application.Dashboard;

public sealed record DashboardReplica(
    Guid NodeId,
    string Host,
    int TcpPort,
    ReplicaState State,
    NodeStatus NodeStatus);

public sealed record DashboardBlock(
    Guid Id,
    int Index,
    int Size,
    string? Checksum,
    IReadOnlyList<DashboardReplica> Replicas);

public sealed record DashboardFile(
    Guid Id,
    string Owner,
    string Path,
    string Name,
    long Size,
    string? ContentHash,
    FileStatus Status,
    DateTimeOffset CreatedAt,
    int BlockCount,
    int HealthyReplicas,
    IReadOnlyList<DashboardBlock> Blocks);
