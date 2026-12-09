using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using MiniVault.Coordinator.Application.Common;
using MiniVault.Coordinator.Configuration;
using MiniVault.Coordinator.Domain.Nodes;
using MiniVault.Coordinator.Hubs;
using MiniVault.Coordinator.Infrastructure.Persistence;
using MiniVault.Coordinator.Infrastructure.StorageNodeClients;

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
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // An upload commit or a cleanup changed the file since it was read.
            return ServiceResult<bool>.Fail(
                "files.concurrent-change",
                "The file changed while it was being deleted. Retry the request.",
                409);
        }

        CoordinatorLog.FileDeleting(logger, file.Id);

        List<PendingDeletion> pending = [];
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
            // A retry is already queued for some pairs if the file's upload went stale earlier.
            var blockIds = pending.Select(p => p.BlockId).ToHashSet();
            var queued = (await db.PendingDeletions
                .Where(p => blockIds.Contains(p.BlockId))
                .Select(p => new { p.BlockId, p.StorageNodeId })
                .ToListAsync(cancellationToken))
                .Select(p => (p.BlockId, p.StorageNodeId))
                .ToHashSet();
            db.PendingDeletions.AddRange(
                pending.Where(p => !queued.Contains((p.BlockId, p.StorageNodeId))));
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