using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MiniVault.Coordinator.Application.Common;
using MiniVault.Coordinator.Configuration;
using MiniVault.Coordinator.Domain.Nodes;
using MiniVault.Coordinator.Hubs;
using MiniVault.Coordinator.Infrastructure.Persistence;
using MiniVault.Coordinator.Infrastructure.StorageNodeClients;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Application.Files;

public sealed class FileDeletionService(
    IDbContextFactory<CoordinatorDbContext> dbFactory,
    IOptions<ClusterOptions> clusterOptions,
    NodeTransfer transfer,
    TimeProvider timeProvider,
    DashboardNotifier notifier,
    ILogger<FileDeletionService> logger)
{
    public async Task<ServiceResult<bool>> DeleteAsync(
        Guid ownerId,
        Guid fileId,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var file = await db.Files
            .Include(f => f.Blocks)
                .ThenInclude(b => b.Replicas)
                    .ThenInclude(r => r.StorageNode)
            .AsSplitQuery()
            .FirstOrDefaultAsync(f => f.Id == fileId && f.OwnerId == ownerId, cancellationToken);

        if (file is null)
        {
            return ServiceResult<bool>.Fail(
                "files.not-found",
                "The file was not found.",
                404);
        }

        var now = timeProvider.GetUtcNow();
        file.MarkDeleting(now);
        await db.SaveChangesAsync(cancellationToken);
        CoordinatorLog.FileDeleting(logger, file.Id);

        var pending = new List<PendingDeletion>();
        foreach (var block in file.Blocks)
        {
            foreach (var replica in block.Replicas)
            {
                var node = replica.StorageNode;
                if (node is null)
                {
                    pending.Add(CreatePendingDeletion(block.Id, replica.StorageNodeId, now, "Node metadata is missing."));
                    continue;
                }

                var response = await transfer.DeleteBlockAsync(
                    node,
                    block.Id,
                    clusterOptions.Value.SharedSecret,
                    cancellationToken);

                if (!response.IsSuccess)
                {
                    pending.Add(CreatePendingDeletion(block.Id, node.Id, now, response.Message));
                    CoordinatorLog.DeletionQueued(logger, block.Id, node.Id);
                }
            }
        }

        if (pending.Count > 0)
        {
            db.PendingDeletions.AddRange(pending);
        }

        db.Files.Remove(file);
        await db.SaveChangesAsync(cancellationToken);

        CoordinatorLog.FileDeleted(logger, file.Id);
        await notifier.NotifyAsync("file-deleted", cancellationToken);

        return ServiceResult<bool>.Ok(true);
    }

    private static PendingDeletion CreatePendingDeletion(
        Guid blockId,
        Guid nodeId,
        DateTimeOffset now,
        string error) =>
        new()
        {
            BlockId = blockId,
            StorageNodeId = nodeId,
            CreatedAt = now,
            LastAttemptAt = now,
            Attempts = 1,
            Error = error.Length <= 1024 ? error : error[..1024],
        };
}
