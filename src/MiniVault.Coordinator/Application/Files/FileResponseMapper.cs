using Microsoft.EntityFrameworkCore;

using MiniVault.Coordinator.Application.Directories;
using MiniVault.Coordinator.Domain.Files;
using MiniVault.Coordinator.Infrastructure.Persistence;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Application.Files;

public static class FileResponseMapper
{
    public static async Task<FileResponse> MapAsync(
        CoordinatorDbContext db,
        FileEntry file,
        bool includeBlocks,
        CancellationToken cancellationToken)
    {
        var paths = await DirectoryPaths.LoadAsync(db, file.OwnerId, cancellationToken);
        var owner = await db.Users
            .Where(u => u.Id == file.OwnerId)
            .Select(u => u.Username)
            .FirstOrDefaultAsync(cancellationToken) ?? "unknown";

        IReadOnlyList<BlockResponse>? blocks = null;
        if (includeBlocks)
        {
            var blockEntities = await db.Blocks
                .Where(b => b.FileId == file.Id)
                .Include(b => b.Replicas)
                .ThenInclude(r => r.StorageNode)
                .AsNoTracking()
                .OrderBy(b => b.Index)
                .ToListAsync(cancellationToken);

            blocks = blockEntities
                .Select(b => new BlockResponse(
                    b.Id,
                    b.Index,
                    b.Size,
                    b.Checksum,
                    b.Replicas
                        .OrderBy(r => r.StorageNodeId)
                        .Select(r => new ReplicaResponse(
                            r.StorageNodeId,
                            r.StorageNode?.Host ?? "unknown",
                            r.StorageNode?.TcpPort ?? 0,
                            r.State,
                            r.StorageNode?.Status ?? NodeStatus.Offline,
                            r.VerifiedAt))
                        .ToArray()))
                .ToArray();
        }

        return new FileResponse(
            file.Id,
            file.OwnerId,
            owner,
            file.ParentDirectoryId,
            paths.ForFile(file),
            file.Name,
            file.Size,
            file.ContentHash,
            file.Status,
            file.CreatedAt,
            blocks);
    }
}