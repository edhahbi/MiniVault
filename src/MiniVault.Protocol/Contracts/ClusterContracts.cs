namespace MiniVault.Protocol.Contracts;

public sealed record NodeRegistrationRequest(
    Guid NodeId,
    string Host,
    int TcpPort,
    long CapacityBytes,
    long UsedBytes,
    IReadOnlyList<Guid> BlockIds,
    int MaxBlockSizeBytes);

public sealed record NodeRegistrationResponse(
    int ReplicationFactor,
    int BlockSizeBytes,
    int HeartbeatIntervalSeconds,
    int SuspectAfterSeconds,
    int OfflineAfterSeconds);

public sealed record NodeHeartbeatRequest(
    Guid NodeId,
    string Host,
    int TcpPort,
    DateTimeOffset Timestamp,
    long CapacityBytes,
    long UsedBytes,
    int BlockCount);

public sealed record NodeHeartbeatResponse(
    bool Accepted,
    DateTimeOffset ServerTime,
    bool RegistrationRequired);

public sealed record ClusterNodeResponse(
    Guid Id,
    string Host,
    int TcpPort,
    NodeStatus Status,
    DateTimeOffset LastHeartbeatAt,
    long CapacityBytes,
    long UsedBytes,
    int BlockCount,
    int ReplicaCount);

public sealed record ClusterStatusResponse(
    int NodesHealthy,
    int NodesSuspect,
    int NodesOffline,
    long TotalCapacityBytes,
    long UsedCapacityBytes,
    int Files,
    int Blocks,
    int HealthyReplicas,
    int UnderReplicatedBlocks,
    int LostBlocks);

public sealed record RepairMetricResponse(
    Guid Id,
    Guid BlockId,
    string? FilePath,
    Guid SourceNodeId,
    Guid DestinationNodeId,
    RepairStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    string? Error);

public sealed record ClusterMetricsResponse(
    int NodesHealthy,
    int NodesSuspect,
    int NodesOffline,
    int NodesDraining,
    long TotalCapacityBytes,
    long UsedCapacityBytes,
    int Files,
    int Blocks,
    int HealthyReplicas,
    int UnderReplicatedBlocks,
    int LostBlocks,
    int RepairsInProgress,
    int RepairsCompleted,
    int RepairsFailed,
    double? AverageRepairDurationSeconds,
    IReadOnlyList<RepairMetricResponse> RecentRepairs);