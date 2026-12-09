using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using MiniVault.Coordinator.Application.Directories;
using MiniVault.Coordinator.Application.Replication;
using MiniVault.Coordinator.Configuration;
using MiniVault.Coordinator.Domain.Nodes;
using MiniVault.Coordinator.Infrastructure.Persistence;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Application.Metrics;

public sealed class MetricsService(
    IDbContextFactory<CoordinatorDbContext> dbFactory,
    IOptions<ClusterOptions> clusterOptions)
{
    public async Task<ClusterStatusResponse> GetStatusAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var replicationFactor = clusterOptions.Value.ReplicationFactor;
        var nodes = await db.StorageNodes.AsNoTracking().ToListAsync(cancellationToken);
        var files = await db.Files.CountAsync(cancellationToken);
        var blocks = await db.Blocks.CountAsync(cancellationToken);
        var healthyReplicas = await db.BlockReplicas.CountAsync(
            r => r.State == ReplicaState.Healthy && r.StorageNode!.Status == NodeStatus.Healthy,
            cancellationToken);

        var underReplicated = await CountUnderReplicatedAsync(db, replicationFactor, cancellationToken);
        var lost = await CountLostAsync(db, cancellationToken);

        return new ClusterStatusResponse(
            nodes.Count(n => n.Status == NodeStatus.Healthy),
            nodes.Count(n => n.Status == NodeStatus.Suspect),
            nodes.Count(n => n.Status == NodeStatus.Offline),
            nodes.Sum(n => n.CapacityBytes),
            nodes.Sum(n => n.UsedBytes),
            files,
            blocks,
            healthyReplicas,
            underReplicated,
            lost);
    }

    /// <summary>Returns the small set of aggregate values needed by external monitoring.</summary>
    public async Task<ClusterHealthResponse> GetHealthAsync(
        DateTimeOffset observedAt,
        CancellationToken cancellationToken)
    {
        var status = await GetStatusAsync(cancellationToken);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var activeRepairs = await db.RepairOperations.CountAsync(
            r => r.Status == RepairStatus.Pending || r.Status == RepairStatus.Copying,
            cancellationToken);

        // Under-replication that is being repaired is normal, so it is reported as a
        // count and handled by its own sustained trigger. "degraded" means the cluster
        // cannot currently meet its replication factor or has lost data.
        var state = status.NodesHealthy == 0
            ? "unavailable"
            : status.LostBlocks > 0 || status.NodesHealthy < clusterOptions.Value.ReplicationFactor
                ? "degraded"
                : "ok";

        return new ClusterHealthResponse(
            state,
            status.NodesHealthy,
            status.NodesSuspect,
            status.NodesOffline,
            status.UnderReplicatedBlocks,
            status.LostBlocks,
            activeRepairs,
            observedAt);
    }

    public async Task<IReadOnlyList<ClusterNodeResponse>> GetNodesAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        return await db.StorageNodes
            .AsNoTracking()
            .OrderBy(n => n.Status)
            .ThenBy(n => n.Host)
            .Select(n => new ClusterNodeResponse(
                n.Id,
                n.Host,
                n.TcpPort,
                n.Status,
                n.LastHeartbeatAt,
                n.CapacityBytes,
                n.UsedBytes,
                n.BlockCount,
                n.Replicas.Count))
            .ToListAsync(cancellationToken);
    }

    public async Task<ClusterMetricsResponse> GetMetricsAsync(CancellationToken cancellationToken)
    {
        var status = await GetStatusAsync(cancellationToken);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var inProgress = await db.RepairOperations.CountAsync(
            r => r.Status == RepairStatus.Pending || r.Status == RepairStatus.Copying,
            cancellationToken);
        var completed = await db.RepairOperations.CountAsync(
            r => r.Status == RepairStatus.Completed,
            cancellationToken);
        var failed = await db.RepairOperations.CountAsync(
            r => r.Status == RepairStatus.Failed,
            cancellationToken);

        var durations = await db.RepairOperations
            .AsNoTracking()
            .Where(r => r.Status == RepairStatus.Completed && r.CompletedAt != null)
            .Select(r => new { r.CreatedAt, r.CompletedAt })
            .ToListAsync(cancellationToken);

        double? averageSeconds = durations.Count == 0
            ? null
            : durations.Average(d => (d.CompletedAt!.Value - d.CreatedAt).TotalSeconds);

        var recent = await GetRepairsAsync(20, cancellationToken);

        return new ClusterMetricsResponse(
            status.NodesHealthy,
            status.NodesSuspect,
            status.NodesOffline,
            0,
            status.TotalCapacityBytes,
            status.UsedCapacityBytes,
            status.Files,
            status.Blocks,
            status.HealthyReplicas,
            status.UnderReplicatedBlocks,
            status.LostBlocks,
            inProgress,
            completed,
            failed,
            averageSeconds,
            recent);
    }

    public async Task<IReadOnlyList<RepairMetricResponse>> GetRepairsAsync(
        int limit,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var repairs = await db.RepairOperations
            .AsNoTracking()
            .Include(r => r.Block)
                .ThenInclude(b => b!.File)
            .OrderByDescending(r => r.CreatedAt)
            .Take(limit)
            .ToListAsync(cancellationToken);

        return await MapRepairsAsync(db, repairs, cancellationToken);
    }

    public async Task<IReadOnlyList<UnderReplicatedBlock>> GetUnderReplicatedBlocksAsync(
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var replicationFactor = clusterOptions.Value.ReplicationFactor;
        var blocks = await db.Blocks
            .AsNoTracking()
            .Include(b => b.File)
            .Include(b => b.Replicas)
                .ThenInclude(r => r.StorageNode)
            .Where(b => b.File!.Status == FileStatus.Available)
            .Where(b => b.Replicas.Count(
                r => r.State == ReplicaState.Healthy && r.StorageNode!.Status == NodeStatus.Healthy) < replicationFactor)
            .OrderBy(b => b.FileId)
            .ThenBy(b => b.Index)
            .Take(200)
            .ToListAsync(cancellationToken);

        var pathsByOwner = new Dictionary<Guid, DirectoryPaths>();
        foreach (var ownerId in blocks
                     .Where(b => b.File is not null)
                     .Select(b => b.File!.OwnerId)
                     .Distinct())
        {
            pathsByOwner[ownerId] = await DirectoryPaths.LoadAsync(db, ownerId, cancellationToken);
        }

        return blocks
            .Where(b => b.File is not null)
            .Select(b =>
            {
                var file = b.File!;
                var path = pathsByOwner.TryGetValue(file.OwnerId, out var paths)
                    ? paths.ForFile(file)
                    : file.Name;

                var replicas = b.Replicas
                    .OrderBy(r => r.StorageNode?.Status)
                    .Select(r => new ReplicaLocation(
                        r.StorageNodeId,
                        r.StorageNode?.Host ?? "unknown",
                        r.StorageNode?.TcpPort ?? 0,
                        r.State,
                        r.StorageNode?.Status ?? NodeStatus.Offline))
                    .ToArray();

                var healthy = b.Replicas.Count(
                    r => r.State == ReplicaState.Healthy && r.StorageNode?.Status == NodeStatus.Healthy);

                return new UnderReplicatedBlock(
                    b.Id,
                    file.Id,
                    path,
                    b.Index,
                    b.Size,
                    healthy,
                    replicationFactor,
                    replicas);
            })
            .ToArray();
    }

    private static async Task<IReadOnlyList<RepairMetricResponse>> MapRepairsAsync(
        CoordinatorDbContext db,
        IReadOnlyList<RepairOperation> repairs,
        CancellationToken cancellationToken)
    {
        var pathsByOwner = new Dictionary<Guid, DirectoryPaths>();
        foreach (var ownerId in repairs
                     .Where(r => r.Block?.File is not null)
                     .Select(r => r.Block!.File!.OwnerId)
                     .Distinct())
        {
            pathsByOwner[ownerId] = await DirectoryPaths.LoadAsync(db, ownerId, cancellationToken);
        }

        return repairs
            .Select(r =>
            {
                string? filePath = null;
                if (r.Block?.File is { } file && pathsByOwner.TryGetValue(file.OwnerId, out var paths))
                {
                    filePath = paths.ForFile(file);
                }

                return new RepairMetricResponse(
                    r.Id,
                    r.BlockId,
                    filePath,
                    r.SourceNodeId,
                    r.DestinationNodeId,
                    r.Status,
                    r.CreatedAt,
                    r.CompletedAt,
                    r.Error);
            })
            .ToArray();
    }

    private static Task<int> CountUnderReplicatedAsync(
        CoordinatorDbContext db,
        int replicationFactor,
        CancellationToken cancellationToken) =>
        db.Blocks.CountAsync(
            b => b.File!.Status == FileStatus.Available
                 && b.Replicas.Count(
                     r => r.State == ReplicaState.Healthy && r.StorageNode!.Status == NodeStatus.Healthy)
                 < replicationFactor,
            cancellationToken);

    private static Task<int> CountLostAsync(
        CoordinatorDbContext db,
        CancellationToken cancellationToken) =>
        db.Blocks.CountAsync(
            b => b.File!.Status == FileStatus.Available
                 && !b.Replicas.Any(
                     r => r.State == ReplicaState.Healthy && r.StorageNode!.Status == NodeStatus.Healthy),
            cancellationToken);
}