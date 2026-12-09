using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using MiniVault.Coordinator.Configuration;
using MiniVault.Coordinator.Domain.Nodes;
using MiniVault.Coordinator.Hubs;
using MiniVault.Coordinator.Infrastructure.Persistence;
using MiniVault.Coordinator.Infrastructure.StorageNodeClients;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Application.Maintenance;

public sealed class CleanupService(
    IDbContextFactory<CoordinatorDbContext> dbFactory,
    IOptions<ClusterOptions> clusterOptions,
    NodeTransfer transfer,
    TimeProvider timeProvider,
    DashboardNotifier notifier,
    ILogger<CleanupService> logger)
{
    private const int MaxDeletionsPerRun = 10;

    public async Task CleanupAsync(CancellationToken cancellationToken)
    {
        var options = clusterOptions.Value;
        var now = timeProvider.GetUtcNow();

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var staleCutoff = now.AddMinutes(-options.StaleUploadMinutes);
        var staleUploads = await db.UploadOperations
            .Include(u => u.File)
                .ThenInclude(f => f!.Blocks)
                    .ThenInclude(b => b.Replicas)
            .AsSplitQuery()
            .Where(u => u.Status == UploadStatus.Pending && u.CreatedAt < staleCutoff)
            .OrderBy(u => u.CreatedAt)
            .Take(20)
            .ToListAsync(cancellationToken);

        foreach (var upload in staleUploads)
        {
            var file = upload.File;
            if (file is null)
            {
                db.UploadOperations.Remove(upload);
                continue;
            }

            foreach (var replica in file.Blocks.SelectMany(b => b.Replicas))
            {
                var exists = await db.PendingDeletions.AnyAsync(
                    p => p.BlockId == replica.BlockId && p.StorageNodeId == replica.StorageNodeId,
                    cancellationToken);

                if (!exists)
                {
                    db.PendingDeletions.Add(new PendingDeletion
                    {
                        BlockId = replica.BlockId,
                        StorageNodeId = replica.StorageNodeId,
                        CreatedAt = now,
                        Error = "Stale upload cleanup.",
                    });
                }
            }

            db.Files.Remove(file);
            CoordinatorLog.StaleUploadCleaned(logger, upload.Id, file.Id);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A stale upload was committed or deleted meanwhile; the next run re-reads it.
            CoordinatorLog.CleanupConflict(logger);
            return;
        }

        var pending = await db.PendingDeletions
            .Include(p => p.StorageNode)
            .OrderBy(p => p.CreatedAt)
            .Take(MaxDeletionsPerRun)
            .ToListAsync(cancellationToken);

        var changed = false;
        foreach (var deletion in pending)
        {
            var node = deletion.StorageNode;
            if (node is null)
            {
                db.PendingDeletions.Remove(deletion);
                changed = true;
                continue;
            }

            var response = await transfer.DeleteBlockAsync(
                node,
                deletion.BlockId,
                options.SharedSecret,
                cancellationToken);

            deletion.LastAttemptAt = timeProvider.GetUtcNow();
            changed = true;

            if (response.IsSuccess)
            {
                db.PendingDeletions.Remove(deletion);
                CoordinatorLog.PendingDeletionProcessed(logger, deletion.BlockId, node.Id);
            }
            else
            {
                deletion.Attempts += 1;
                deletion.Error = Truncate(response.Message, 1024);
                CoordinatorLog.PendingDeletionFailed(logger, deletion.BlockId, node.Id, response.Message);
            }
        }

        if (changed)
        {
            await db.SaveChangesAsync(cancellationToken);
            await notifier.NotifyAsync("cleanup", cancellationToken);
        }
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}