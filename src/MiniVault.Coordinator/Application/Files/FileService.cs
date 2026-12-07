using Microsoft.EntityFrameworkCore;
using MiniVault.Coordinator.Application.Common;
using MiniVault.Coordinator.Application.Directories;
using MiniVault.Coordinator.Infrastructure.Persistence;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Application.Files;

public sealed class FileService(IDbContextFactory<CoordinatorDbContext> dbFactory)
{
    public async Task<ServiceResult<FileResponse>> GetAsync(
        Guid ownerId,
        Guid fileId,
        bool includeBlocks,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var file = await db.Files
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == fileId && f.OwnerId == ownerId, cancellationToken);

        if (file is null)
        {
            return ServiceResult<FileResponse>.Fail(
                "files.not-found",
                "The file was not found.",
                404);
        }

        return ServiceResult<FileResponse>.Ok(
            await FileResponseMapper.MapAsync(db, file, includeBlocks, cancellationToken));
    }

    public async Task<ServiceResult<FileResponse>> GetByPathAsync(
        Guid ownerId,
        string? path,
        bool includeBlocks,
        CancellationToken cancellationToken)
    {
        string parentPath;
        string name;
        try
        {
            var normalized = VaultPath.Normalize(path);
            (parentPath, name) = VaultPath.SplitParent(normalized);
            VaultPath.ValidateSegment(name);
        }
        catch (ArgumentException exception)
        {
            return ServiceResult<FileResponse>.Fail(
                "files.invalid-path",
                exception.Message,
                400);
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var parent = await DirectoryService.ResolveAsync(db, ownerId, parentPath, cancellationToken);
        if (parent is null)
        {
            return ServiceResult<FileResponse>.Fail(
                "files.not-found",
                "The file was not found.",
                404);
        }

        var file = await db.Files
            .AsNoTracking()
            .FirstOrDefaultAsync(
                f => f.OwnerId == ownerId && f.ParentDirectoryId == parent.Id && f.Name == name,
                cancellationToken);

        if (file is null)
        {
            return ServiceResult<FileResponse>.Fail(
                "files.not-found",
                "The file was not found.",
                404);
        }

        return ServiceResult<FileResponse>.Ok(
            await FileResponseMapper.MapAsync(db, file, includeBlocks, cancellationToken));
    }

    public async Task<ServiceResult<DownloadPlanResponse>> GetDownloadPlanAsync(
        Guid ownerId,
        Guid fileId,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var file = await db.Files
            .AsNoTracking()
            .Include(f => f.Blocks)
                .ThenInclude(b => b.Replicas)
                    .ThenInclude(r => r.StorageNode)
            .AsSplitQuery()
            .FirstOrDefaultAsync(f => f.Id == fileId && f.OwnerId == ownerId, cancellationToken);

        if (file is null)
        {
            return ServiceResult<DownloadPlanResponse>.Fail(
                "files.not-found",
                "The file was not found.",
                404);
        }

        if (file.Status != FileStatus.Available || file.ContentHash is null)
        {
            return ServiceResult<DownloadPlanResponse>.Fail(
                "files.not-available",
                $"The file is {file.Status} and cannot be downloaded.",
                409);
        }

        var blocks = file.Blocks
            .OrderBy(b => b.Index)
            .Select(b => new DownloadBlockPlan(
                b.Id,
                b.Index,
                b.Size,
                b.Checksum ?? string.Empty,
                b.Replicas
                    .Where(r => r.StorageNode is not null)
                    .OrderBy(r => r.StorageNode!.Status == NodeStatus.Healthy ? 0 : 1)
                    .ThenBy(r => r.State == ReplicaState.Healthy ? 0 : 1)
                    .ThenBy(r => r.StorageNodeId)
                    .Select(r => new DownloadReplica(
                        r.StorageNodeId,
                        r.StorageNode!.Host,
                        r.StorageNode.TcpPort,
                        r.State,
                        r.StorageNode.Status))
                    .ToArray()))
            .ToArray();

        return ServiceResult<DownloadPlanResponse>.Ok(
            new DownloadPlanResponse(file.Id, file.Name, file.Size, file.ContentHash, blocks));
    }
}
