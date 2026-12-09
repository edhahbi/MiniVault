using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using MiniVault.Coordinator.Configuration;
using MiniVault.Coordinator.Domain.Files;
using MiniVault.Coordinator.Domain.Nodes;
using MiniVault.Coordinator.Hubs;
using MiniVault.Coordinator.Infrastructure.Persistence;
using MiniVault.Coordinator.Infrastructure.StorageNodeClients;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Application.Replication;

public sealed class RepairService(
    IDbContextFactory<CoordinatorDbContext> dbFactory,
    IOptions<ClusterOptions> clusterOptions,
    NodeTransfer transfer,
    TimeProvider timeProvider,
    DashboardNotifier notifier,
    ILogger<RepairService> logger)
{
    public async Task ScanAndRepairAsync(CancellationToken cancellationToken)
    {
        var options = clusterOptions.Value;

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var candidates = await db.Blocks
            .Include(b => b.File)
            .Include(b => b.Replicas)
                .ThenInclude(r => r.StorageNode)
            .Where(b => b.File!.Status == FileStatus.Available)
            .Where(b => b.Replicas.Count(
                r => r.State == ReplicaState.Healthy && r.StorageNode!.Status == NodeStatus.Healthy)
                < options.ReplicationFactor)
            .OrderBy(b => b.CreatedAt)
            .Take(options.MaxRepairOperationsPerScan)
            .ToListAsync(cancellationToken);

        foreach (var block in candidates)
        {
            var healthyReplicas = block.Replicas
                .Where(r => r.State == ReplicaState.Healthy && r.StorageNode is { Status: NodeStatus.Healthy })
                .ToList();

            if (healthyReplicas.Count == 0)
            {
                CoordinatorLog.BlockLost(logger, block.Id, block.FileId);
                continue;
            }

            if (block.Checksum is null)
            {
                continue;
            }

            var alreadyActive = await db.RepairOperations.AnyAsync(
                r => r.BlockId == block.Id
                     && (r.Status == RepairStatus.Pending || r.Status == RepairStatus.Copying),
                cancellationToken);

            if (alreadyActive)
            {
                continue;
            }

            var source = healthyReplicas
                .OrderBy(r => r.StorageNode!.Utilization)
                .First();

            var replicaNodeIds = block.Replicas.Select(r => r.StorageNodeId).ToHashSet();
            var destinations = await db.StorageNodes
                .Where(n => n.Status == NodeStatus.Healthy
                            && !replicaNodeIds.Contains(n.Id)
                            && n.CapacityBytes - n.UsedBytes >= block.Size)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var destination = destinations
                .OrderBy(n => n.Utilization)
                .FirstOrDefault();

            if (destination is null)
            {
                continue;
            }

            var now = timeProvider.GetUtcNow();
            var operation = new RepairOperation
            {
                BlockId = block.Id,
                SourceNodeId = source.StorageNodeId,
                DestinationNodeId = destination.Id,
                CreatedAt = now,
            };
            operation.StartCopying();

            db.RepairOperations.Add(operation);
            await db.SaveChangesAsync(cancellationToken);

            CoordinatorLog.RepairStarted(logger, block.Id, source.StorageNodeId, destination.Id);

            var response = await transfer.CopyBlockAsync(
                source.StorageNode!,
                destination,
                block.Id,
                block.Checksum,
                options.SharedSecret,
                cancellationToken);

            if (response.IsSuccess)
            {
                var completedAt = timeProvider.GetUtcNow();
                operation.MarkCompleted(completedAt);

                var replica = block.Replicas.FirstOrDefault(r => r.StorageNodeId == destination.Id);
                if (replica is null)
                {
                    replica = new BlockReplica
                    {
                        BlockId = block.Id,
                        StorageNodeId = destination.Id,
                    };
                    block.Replicas.Add(replica);
                }

                replica.MarkHealthy(completedAt);
                await db.SaveChangesAsync(cancellationToken);

                // Count the copy against the destination until its next heartbeat reports the
                // real figures. An atomic increment, so it cannot conflict with that heartbeat.
                await db.StorageNodes
                    .Where(n => n.Id == destination.Id)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(n => n.UsedBytes, n => n.UsedBytes + block.Size)
                            .SetProperty(n => n.BlockCount, n => n.BlockCount + 1),
                        cancellationToken);

                CoordinatorLog.RepairCompleted(logger, block.Id, destination.Id);
                await notifier.NotifyAsync("repair-completed", cancellationToken);
            }
            else
            {
                operation.MarkFailed(response.Message, timeProvider.GetUtcNow());

                await db.SaveChangesAsync(cancellationToken);

                CoordinatorLog.RepairFailed(logger, block.Id, destination.Id, response.Message);
                await notifier.NotifyAsync("repair-failed", cancellationToken);
            }
        }
    }
}