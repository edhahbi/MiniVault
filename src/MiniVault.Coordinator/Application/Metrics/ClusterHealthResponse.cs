namespace MiniVault.Coordinator.Application.Metrics;

/// <summary>
/// Aggregate, non-sensitive cluster state exposed to infrastructure monitoring.
/// It deliberately omits file names, paths, user identities and node addresses.
/// </summary>
public sealed record ClusterHealthResponse(
    string Status,
    int HealthyNodes,
    int SuspectNodes,
    int OfflineNodes,
    int UnderReplicatedBlocks,
    int LostBlocks,
    int ActiveRepairs,
    DateTimeOffset ObservedAt);
