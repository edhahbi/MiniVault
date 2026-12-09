using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using MiniVault.Coordinator.Application.Common;
using MiniVault.Coordinator.Configuration;
using MiniVault.Coordinator.Domain.Nodes;
using MiniVault.Coordinator.Hubs;
using MiniVault.Coordinator.Infrastructure.Persistence;
using MiniVault.Protocol.Contracts;
using MiniVault.Protocol.Endpoints;

namespace MiniVault.Coordinator.Application.Nodes;

public sealed class NodeRegistry(
    IDbContextFactory<CoordinatorDbContext> dbFactory,
    IOptions<ClusterOptions> clusterOptions,
    TimeProvider timeProvider,
    DashboardNotifier notifier,
    ILogger<NodeRegistry> logger)
{
    public async Task<ServiceResult<NodeRegistrationResponse>> RegisterAsync(
        NodeRegistrationRequest request,
        CancellationToken cancellationToken)
    {
        if (request.NodeId == Guid.Empty)
        {
            return ServiceResult<NodeRegistrationResponse>.Fail(
                "nodes.invalid-id",
                "A node id is required.",
                400);
        }

        if (!IsValidAdvertisedHost(request.Host, clusterOptions.Value))
        {
            return ServiceResult<NodeRegistrationResponse>.Fail(
                "nodes.invalid-endpoint",
                "The advertised host or port is not valid.",
                400);
        }

        if (!new NodeEndpoint(request.Host, request.TcpPort).IsValid)
        {
            return ServiceResult<NodeRegistrationResponse>.Fail(
                "nodes.invalid-endpoint",
                "The advertised host or port is not valid.",
                400);
        }

        var blockSizeBytes = clusterOptions.Value.BlockSizeBytes;
        if (request.MaxBlockSizeBytes < blockSizeBytes)
        {
            // A node that cannot accept a full block would fail every PutBlock (G-11). A node
            // only heartbeats after it registers, so a rejected node is never used for placement.
            CoordinatorLog.NodeBlockSizeRejected(logger, request.NodeId, request.MaxBlockSizeBytes, blockSizeBytes);
            return ServiceResult<NodeRegistrationResponse>.Fail(
                "nodes.block-size-unsupported",
                $"The node accepts blocks of at most {request.MaxBlockSizeBytes} bytes, "
                + $"but the cluster block size is {blockSizeBytes} bytes. "
                + "Raise Node:MaxBlockSizeBytes (and Node:MaxPayloadBytes) on the node.",
                400);
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var now = timeProvider.GetUtcNow();
        var node = await db.StorageNodes
            .Include(n => n.Replicas)
            .FirstOrDefaultAsync(n => n.Id == request.NodeId, cancellationToken);

        var isNew = node is null;
        var oldStatus = node?.Status;
        if (node is null)
        {
            node = new StorageNode
            {
                Id = request.NodeId,
                RegisteredAt = now,
            };
            db.StorageNodes.Add(node);
        }

        node.ApplyHeartbeat(
            request.Host,
            request.TcpPort,
            request.CapacityBytes,
            request.UsedBytes,
            request.BlockIds.Count,
            now);

        var localBlocks = request.BlockIds.ToHashSet();

        // Copying replicas belong to an upload or repair in progress; only that operation
        // may make them Healthy (DATA_MODEL §5).
        foreach (var replica in node.Replicas.Where(r => r.State != ReplicaState.Copying))
        {
            if (localBlocks.Contains(replica.BlockId))
            {
                replica.MarkHealthy(now);
            }
            else
            {
                replica.MarkMissing();
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        CoordinatorLog.NodeRegistered(logger, node.Id, node.Host, node.TcpPort, request.BlockIds.Count);

        if (isNew || oldStatus != node.Status)
        {
            await notifier.NotifyAsync("node-registered", cancellationToken);
        }

        var options = clusterOptions.Value;
        return ServiceResult<NodeRegistrationResponse>.Ok(
            new NodeRegistrationResponse(
                options.ReplicationFactor,
                options.BlockSizeBytes,
                options.HeartbeatIntervalSeconds,
                options.SuspectAfterSeconds,
                options.OfflineAfterSeconds));
    }

    public async Task<NodeHeartbeatResponse> HeartbeatAsync(
        NodeHeartbeatRequest request,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var now = timeProvider.GetUtcNow();
        var node = await db.StorageNodes
            .Include(n => n.Replicas)
            .FirstOrDefaultAsync(n => n.Id == request.NodeId, cancellationToken);

        if (node is null)
        {
            CoordinatorLog.UnknownNodeHeartbeat(logger, request.NodeId);
            return new NodeHeartbeatResponse(false, now, RegistrationRequired: true);
        }

        var oldStatus = node.Status;
        node.ApplyHeartbeat(
            request.Host,
            request.TcpPort,
            request.CapacityBytes,
            request.UsedBytes,
            request.BlockCount,
            now);

        if (oldStatus != NodeStatus.Healthy)
        {
            foreach (var replica in node.Replicas.Where(r => r.State == ReplicaState.Suspected))
            {
                replica.MarkHealthy(now);
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        if (oldStatus != node.Status)
        {
            CoordinatorLog.NodeStatusChanged(logger, node.Id, oldStatus, node.Status);
            await notifier.NotifyAsync("node-status-changed", cancellationToken);
        }

        return new NodeHeartbeatResponse(true, now, RegistrationRequired: false);
    }

    public async Task MonitorAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var options = clusterOptions.Value;
        var now = timeProvider.GetUtcNow();
        var nodes = await db.StorageNodes
            .Include(n => n.Replicas)
            .ToListAsync(cancellationToken);

        var changed = false;
        foreach (var node in nodes)
        {
            if (node.Status == NodeStatus.Draining)
            {
                continue;
            }

            // Only heartbeats make a node Healthy; the monitor only moves it towards Offline,
            // one step per scan: Healthy -> Suspect -> Offline (DATA_MODEL §6).
            var elapsed = now - node.LastHeartbeatAt;
            var oldStatus = node.Status;
            if (oldStatus == NodeStatus.Healthy && elapsed.TotalSeconds > options.SuspectAfterSeconds)
            {
                node.MarkSuspect();
                foreach (var replica in node.Replicas.Where(r => r.State == ReplicaState.Healthy))
                {
                    replica.MarkSuspected();
                }
            }
            else if (oldStatus == NodeStatus.Suspect && elapsed.TotalSeconds > options.OfflineAfterSeconds)
            {
                node.MarkOffline();
                foreach (var replica in node.Replicas.Where(r => r.State is ReplicaState.Healthy or ReplicaState.Suspected))
                {
                    replica.MarkMissing();
                }
            }
            else
            {
                continue;
            }

            CoordinatorLog.NodeStatusChanged(logger, node.Id, oldStatus, node.Status);
            changed = true;
        }

        if (changed)
        {
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // A heartbeat arrived after the scan read the node; the next scan re-reads it.
                CoordinatorLog.NodeMonitorConflict(logger);
                return;
            }

            await notifier.NotifyAsync("node-monitor", cancellationToken);
        }
    }

    private static bool IsValidAdvertisedHost(string host, ClusterOptions options)
    {
        if (string.IsNullOrWhiteSpace(host)
            || host.Length > 255
            || host.Contains("://", StringComparison.Ordinal)
            || host.Contains('/', StringComparison.Ordinal)
            || host.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        if (options.AllowedNodeHosts.Length == 0)
        {
            return true;
        }

        return options.AllowedNodeHosts.Contains(host, StringComparer.OrdinalIgnoreCase);
    }
}