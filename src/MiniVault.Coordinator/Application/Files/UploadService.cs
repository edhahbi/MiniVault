using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using MiniVault.Coordinator.Application.Common;
using MiniVault.Coordinator.Application.Directories;
using MiniVault.Coordinator.Configuration;
using MiniVault.Coordinator.Domain.Files;
using MiniVault.Coordinator.Hubs;
using MiniVault.Coordinator.Infrastructure.Persistence;
using MiniVault.Protocol.Checksums;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Application.Files;

public sealed class UploadService(
    IDbContextFactory<CoordinatorDbContext> dbFactory,
    IOptions<ClusterOptions> clusterOptions,
    TimeProvider timeProvider,
    DashboardNotifier notifier,
    ILogger<UploadService> logger)
{
    private const int MaxBlocksPerFile = 100_000;

    public async Task<ServiceResult<UploadPlanResponse>> InitiateAsync(
        Guid ownerId,
        UploadInitiateRequest request,
        CancellationToken cancellationToken)
    {
        var options = clusterOptions.Value;

        if (request.Size < 0)
        {
            return ServiceResult<UploadPlanResponse>.Fail(
                "uploads.invalid-size",
                "File size cannot be negative.",
                400);
        }

        if (request.Size > options.MaxFileSizeBytes)
        {
            return ServiceResult<UploadPlanResponse>.Fail(
                "uploads.file-too-large",
                $"File size exceeds the maximum of {options.MaxFileSizeBytes} bytes.",
                400);
        }

        if (request.ContentHash is not null && !Validation.IsValidContentHash(request.ContentHash))
        {
            return ServiceResult<UploadPlanResponse>.Fail(
                "uploads.invalid-content-hash",
                "ContentHash must be a SHA-256 hex string.",
                400);
        }

        if (request.Size > 0 && request.ContentHash is null)
        {
            return ServiceResult<UploadPlanResponse>.Fail(
                "uploads.content-hash-required",
                "ContentHash is required so downloads can verify file integrity.",
                400);
        }

        string parentPath;
        string name;
        try
        {
            var normalized = VaultPath.Normalize(request.Path);
            (parentPath, name) = VaultPath.SplitParent(normalized);
            VaultPath.ValidateSegment(name);
        }
        catch (ArgumentException exception)
        {
            return ServiceResult<UploadPlanResponse>.Fail(
                "uploads.invalid-path",
                exception.Message,
                400);
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var parent = await DirectoryService.ResolveAsync(db, ownerId, parentPath, cancellationToken);
        if (parent is null)
        {
            return ServiceResult<UploadPlanResponse>.Fail(
                "uploads.parent-not-found",
                $"Parent directory '{parentPath}' was not found.",
                404);
        }

        var fileExists = await db.Files.AnyAsync(
            f => f.OwnerId == ownerId && f.ParentDirectoryId == parent.Id && f.Name == name,
            cancellationToken);

        var directoryExists = await db.DirectoryEntries.AnyAsync(
            d => d.OwnerId == ownerId && d.ParentDirectoryId == parent.Id && d.Name == name,
            cancellationToken);

        if (fileExists || directoryExists)
        {
            return ServiceResult<UploadPlanResponse>.Fail(
                "uploads.already-exists",
                $"An entry named '{name}' already exists in that directory.",
                409);
        }

        var blockSize = options.BlockSizeBytes;
        var blockCount = request.Size == 0
            ? 0
            : (int)((request.Size + blockSize - 1) / blockSize);

        if (blockCount > MaxBlocksPerFile)
        {
            return ServiceResult<UploadPlanResponse>.Fail(
                "uploads.too-many-blocks",
                $"The file would require more than {MaxBlocksPerFile} blocks.",
                400);
        }

        var nodes = blockCount == 0
            ? []
            : await db.StorageNodes
                .Where(n => n.Status == NodeStatus.Healthy && n.CapacityBytes > 0)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

        if (blockCount > 0 && nodes.Count < options.ReplicationFactor)
        {
            return ServiceResult<UploadPlanResponse>.Fail(
                "cluster.insufficient-nodes",
                $"At least {options.ReplicationFactor} healthy storage nodes are required.",
                503);
        }

        var now = timeProvider.GetUtcNow();
        var fileId = Guid.NewGuid();
        var uploadId = Guid.NewGuid();
        var file = new FileEntry
        {
            Id = fileId,
            OwnerId = ownerId,
            ParentDirectoryId = parent.Id,
            Name = name,
            Size = request.Size,
            ContentHash = request.ContentHash,
            Status = FileStatus.Uploading,
            CreatedAt = now,
            UpdatedAt = now,
        };

        var upload = new UploadOperation
        {
            Id = uploadId,
            FileId = fileId,
            Status = UploadStatus.Pending,
            CreatedAt = now,
        };

        var projectedUsage = nodes.ToDictionary(n => n.Id, n => n.UsedBytes);
        var plans = new List<UploadBlockPlan>(blockCount);

        for (var index = 0; index < blockCount; index++)
        {
            var size = (int)Math.Min(blockSize, request.Size - ((long)index * blockSize));
            var candidates = nodes
                .Where(n => n.CapacityBytes - projectedUsage[n.Id] >= size)
                .OrderBy(n => (double)projectedUsage[n.Id] / n.CapacityBytes)
                .ThenBy(n => n.Id)
                .Take(options.ReplicationFactor)
                .ToList();

            if (candidates.Count < options.ReplicationFactor)
            {
                return ServiceResult<UploadPlanResponse>.Fail(
                    "cluster.insufficient-capacity",
                    "The cluster does not have enough free space for the requested replication factor.",
                    503);
            }

            var block = new Block
            {
                Id = Guid.NewGuid(),
                FileId = fileId,
                Index = index,
                Size = size,
                CreatedAt = now,
            };

            var destinations = new List<UploadDestination>(candidates.Count);
            foreach (var node in candidates)
            {
                projectedUsage[node.Id] += size;
                block.Replicas.Add(new BlockReplica
                {
                    BlockId = block.Id,
                    StorageNodeId = node.Id,
                    State = ReplicaState.Copying,
                });
                destinations.Add(new UploadDestination(node.Id, node.Host, node.TcpPort));
            }

            file.Blocks.Add(block);
            plans.Add(new UploadBlockPlan(block.Id, index, size, destinations));
        }

        db.Files.Add(file);
        db.UploadOperations.Add(upload);
        await db.SaveChangesAsync(cancellationToken);

        CoordinatorLog.UploadInitiated(logger, uploadId, fileId, blockCount);
        await notifier.NotifyAsync("upload-initiated", cancellationToken);

        return ServiceResult<UploadPlanResponse>.Ok(
            new UploadPlanResponse(fileId, uploadId, blockSize, plans));
    }

    public async Task<ServiceResult<FileResponse>> CompleteAsync(
        Guid ownerId,
        Guid uploadId,
        UploadCompleteRequest request,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var upload = await db.UploadOperations
            .Include(u => u.File)
                .ThenInclude(f => f!.Blocks)
                    .ThenInclude(b => b.Replicas)
            .AsSplitQuery()
            .FirstOrDefaultAsync(
                u => u.Id == uploadId && u.File!.OwnerId == ownerId,
                cancellationToken);

        if (upload is null)
        {
            return ServiceResult<FileResponse>.Fail(
                "uploads.not-found",
                "The upload was not found.",
                404);
        }

        var file = upload.File!;
        if (upload.Status == UploadStatus.Completed)
        {
            return ServiceResult<FileResponse>.Ok(
                await FileResponseMapper.MapAsync(db, file, includeBlocks: true, cancellationToken));
        }

        if (upload.Status == UploadStatus.Failed)
        {
            return ServiceResult<FileResponse>.Fail(
                "uploads.failed",
                upload.Error ?? "The upload has failed.",
                409);
        }

        var acks = new Dictionary<(Guid BlockId, Guid NodeId), BlockAck>();
        foreach (var ack in request.Acks ?? [])
        {
            if (ack.BlockId == Guid.Empty || ack.NodeId == Guid.Empty)
            {
                return ServiceResult<FileResponse>.Fail(
                    "uploads.invalid-ack",
                    "Every acknowledgement needs a block id and a node id.",
                    400);
            }

            if (!Validation.IsValidContentHash(ack.Checksum))
            {
                return ServiceResult<FileResponse>.Fail(
                    "uploads.invalid-ack",
                    "Every acknowledgement needs a SHA-256 checksum.",
                    400);
            }

            if (!acks.TryAdd((ack.BlockId, ack.NodeId), ack))
            {
                return ServiceResult<FileResponse>.Fail(
                    "uploads.duplicate-ack",
                    "An acknowledgement was submitted more than once.",
                    400);
            }
        }

        var expected = new HashSet<(Guid BlockId, Guid NodeId)>();
        var missing = 0;
        var now = timeProvider.GetUtcNow();

        foreach (var block in file.Blocks)
        {
            string? checksum = null;
            foreach (var replica in block.Replicas)
            {
                expected.Add((block.Id, replica.StorageNodeId));
                if (!acks.TryGetValue((block.Id, replica.StorageNodeId), out var ack))
                {
                    missing++;
                    continue;
                }

                if (ack.Size != block.Size)
                {
                    return ServiceResult<FileResponse>.Fail(
                        "uploads.size-mismatch",
                        $"Block {block.Index} was acknowledged with an unexpected size.",
                        400);
                }

                if (checksum is null)
                {
                    checksum = ack.Checksum;
                }
                else if (!string.Equals(checksum, ack.Checksum, StringComparison.OrdinalIgnoreCase))
                {
                    return ServiceResult<FileResponse>.Fail(
                        "uploads.checksum-mismatch",
                        $"Replicas of block {block.Index} reported different checksums.",
                        409);
                }

                replica.MarkHealthy(now);
            }

            if (checksum is null)
            {
                missing++;
            }
            else
            {
                block.Checksum = checksum;
            }
        }

        if (acks.Keys.Any(key => !expected.Contains(key)))
        {
            return ServiceResult<FileResponse>.Fail(
                "uploads.unknown-ack",
                "An acknowledgement references a block or node that is not part of this upload.",
                400);
        }

        if (missing > 0)
        {
            CoordinatorLog.UploadIncomplete(
                logger,
                uploadId,
                file.Id,
                $"{missing} replica acknowledgements are missing.");

            return ServiceResult<FileResponse>.Fail(
                "uploads.incomplete",
                $"{missing} replica acknowledgements are missing.",
                409);
        }

        var contentHash = file.ContentHash ?? Sha256Checksum.Compute([]);
        file.MarkAvailable(contentHash, now);
        upload.MarkCompleted(now);
        await db.SaveChangesAsync(cancellationToken);

        CoordinatorLog.UploadCompleted(logger, uploadId, file.Id);
        await notifier.NotifyAsync("upload-completed", cancellationToken);

        return ServiceResult<FileResponse>.Ok(
            await FileResponseMapper.MapAsync(db, file, includeBlocks: true, cancellationToken));
    }
}