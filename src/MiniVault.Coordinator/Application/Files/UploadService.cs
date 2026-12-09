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
    private const int MaxIdempotencyKeyLength = 128;
    private const string IdempotencyIndex = "IX_UploadOperations_OwnerId_IdempotencyKey";
    private const string FileNameIndex = "IX_Files_OwnerId_ParentDirectoryId_Name";

    /// <summary>
    /// Plans an upload. With an <paramref name="idempotencyKey"/>, repeating the same request
    /// returns the original plan, and reusing the key for a different request is a conflict (G-04).
    /// The key is kept as long as the upload record exists.
    /// </summary>
    public async Task<ServiceResult<UploadPlanResponse>> InitiateAsync(
        Guid ownerId,
        UploadInitiateRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var options = clusterOptions.Value;

        if (idempotencyKey is not null && !IsValidIdempotencyKey(idempotencyKey))
        {
            return ServiceResult<UploadPlanResponse>.Fail(
                "idempotency.invalid-key",
                $"An idempotency key must be 1 to {MaxIdempotencyKeyLength} visible ASCII characters.",
                400);
        }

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

        string normalized;
        string parentPath;
        string name;
        try
        {
            normalized = VaultPath.Normalize(request.Path);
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

        var requestHash = idempotencyKey is null
            ? null
            : HashRequest(normalized, request.Size, request.ContentHash);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        if (idempotencyKey is not null
            && await ReplayAsync(db, ownerId, idempotencyKey, requestHash!, cancellationToken) is { } replayed)
        {
            return replayed;
        }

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
            return await NameTakenAsync(ownerId, name, idempotencyKey, requestHash, cancellationToken);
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
            CreatedAt = now,
            UpdatedAt = now,
        };

        var upload = new UploadOperation
        {
            Id = uploadId,
            FileId = fileId,
            OwnerId = ownerId,
            IdempotencyKey = idempotencyKey,
            RequestHash = requestHash,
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
                });
                destinations.Add(new UploadDestination(node.Id, node.Host, node.TcpPort));
            }

            file.Blocks.Add(block);
            plans.Add(new UploadBlockPlan(block.Id, index, size, destinations));
        }

        db.Files.Add(file);
        db.UploadOperations.Add(upload);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (DbErrors.IsUniqueViolation(exception, IdempotencyIndex))
        {
            // A concurrent request with the same key won the race; answer as that request did.
            await using var fresh = await dbFactory.CreateDbContextAsync(cancellationToken);
            return await ReplayAsync(fresh, ownerId, idempotencyKey!, requestHash!, cancellationToken)
                ?? throw new InvalidOperationException("The idempotency key conflicted but no upload holds it.", exception);
        }
        catch (DbUpdateException exception) when (DbErrors.IsUniqueViolation(exception, FileNameIndex))
        {
            // A concurrent upload took the name between the existence check and the insert.
            return await NameTakenAsync(ownerId, name, idempotencyKey, requestHash, cancellationToken);
        }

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

        if (file.Status != FileStatus.Uploading)
        {
            return FileNoLongerUploading();
        }

        Dictionary<(Guid BlockId, Guid NodeId), BlockAck> acks = [];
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

        HashSet<(Guid BlockId, Guid NodeId)> expected = [];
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
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The file changed since it was read: another completion committed it, or a delete
            // or stale-upload cleanup got there first. Answer from what is stored now.
            return await CompletedResultAsync(ownerId, uploadId, cancellationToken);
        }

        CoordinatorLog.UploadCompleted(logger, uploadId, file.Id);
        await notifier.NotifyAsync("upload-completed", cancellationToken);

        return ServiceResult<FileResponse>.Ok(
            await FileResponseMapper.MapAsync(db, file, includeBlocks: true, cancellationToken));
    }

    /// <summary>
    /// The name is taken. If this request carries a key, the holder may be the same request
    /// committed concurrently (it inserts the file before the key), so answer as that one did.
    /// </summary>
    private async Task<ServiceResult<UploadPlanResponse>> NameTakenAsync(
        Guid ownerId,
        string name,
        string? idempotencyKey,
        string? requestHash,
        CancellationToken cancellationToken)
    {
        if (idempotencyKey is not null)
        {
            await using var fresh = await dbFactory.CreateDbContextAsync(cancellationToken);
            if (await ReplayAsync(fresh, ownerId, idempotencyKey, requestHash!, cancellationToken) is { } replayed)
            {
                return replayed;
            }
        }

        return ServiceResult<UploadPlanResponse>.Fail(
            "uploads.already-exists",
            $"An entry named '{name}' already exists in that directory.",
            409);
    }

    private static ServiceResult<FileResponse> FileNoLongerUploading() =>
        ServiceResult<FileResponse>.Fail(
            "uploads.file-not-uploading",
            "The file is no longer being uploaded; it may have been deleted.",
            409);

    private async Task<ServiceResult<FileResponse>> CompletedResultAsync(
        Guid ownerId,
        Guid uploadId,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var upload = await db.UploadOperations
            .AsNoTracking()
            .Include(u => u.File)
            .FirstOrDefaultAsync(u => u.Id == uploadId && u.OwnerId == ownerId, cancellationToken);

        if (upload is { Status: UploadStatus.Completed, File: { } file })
        {
            return ServiceResult<FileResponse>.Ok(
                await FileResponseMapper.MapAsync(db, file, includeBlocks: true, cancellationToken));
        }

        return FileNoLongerUploading();
    }

    /// <summary>
    /// The stored answer for an idempotency key: the original plan when the request matches,
    /// a conflict when it differs, or null when no upload holds the key.
    /// </summary>
    private async Task<ServiceResult<UploadPlanResponse>?> ReplayAsync(
        CoordinatorDbContext db,
        Guid ownerId,
        string idempotencyKey,
        string requestHash,
        CancellationToken cancellationToken)
    {
        var original = await db.UploadOperations
            .AsNoTracking()
            .Where(u => u.OwnerId == ownerId && u.IdempotencyKey == idempotencyKey)
            .Select(u => new { u.Id, u.FileId, u.RequestHash })
            .FirstOrDefaultAsync(cancellationToken);

        if (original is null)
        {
            return null;
        }

        if (!string.Equals(original.RequestHash, requestHash, StringComparison.Ordinal))
        {
            return ServiceResult<UploadPlanResponse>.Fail(
                "idempotency.conflict",
                "This idempotency key was already used for a different upload request.",
                409);
        }

        var blocks = await db.Blocks
            .AsNoTracking()
            .Where(b => b.FileId == original.FileId)
            .OrderBy(b => b.Index)
            .Select(b => new
            {
                b.Id,
                b.Index,
                b.Size,
                Destinations = b.Replicas
                    .OrderBy(r => r.StorageNodeId)
                    .Select(r => new UploadDestination(r.StorageNodeId, r.StorageNode!.Host, r.StorageNode.TcpPort))
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        return ServiceResult<UploadPlanResponse>.Ok(
            new UploadPlanResponse(
                original.FileId,
                original.Id,
                clusterOptions.Value.BlockSizeBytes,
                [.. blocks.Select(b => new UploadBlockPlan(b.Id, b.Index, b.Size, b.Destinations))]));
    }

    private static string HashRequest(string normalizedPath, long size, string? contentHash) =>
        Sha256Checksum.Compute(
            System.Text.Encoding.UTF8.GetBytes(
                $"{normalizedPath}\n{size}\n{contentHash?.ToLowerInvariant()}"));

    private static bool IsValidIdempotencyKey(string key) =>
        key.Length is > 0 and <= MaxIdempotencyKeyLength
        && key.All(character => character is >= '!' and <= '~');
}