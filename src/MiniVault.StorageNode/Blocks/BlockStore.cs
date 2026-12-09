using System.Collections.Concurrent;

using Microsoft.Extensions.Options;

using MiniVault.Protocol.Checksums;
using MiniVault.StorageNode.Configuration;

namespace MiniVault.StorageNode.Blocks;

public enum BlockStorePutStatus
{
    Ok,
    AlreadyExists,
    ChecksumMismatch,
    InsufficientSpace,
    InvalidRequest,
    IOError,
}

public sealed record BlockStorePutResult(BlockStorePutStatus Status, string? Message = null);

public enum BlockStoreGetStatus
{
    Ok,
    NotFound,
    IOError,
}

public sealed record BlockStoreGetResult(BlockStoreGetStatus Status, byte[]? Data = null, string? Checksum = null);

/// <summary>
/// Local block storage rooted at a data directory.
/// </summary>
/// <remarks>
/// <para>
/// Persistence boundary (ADR-0007): a block is written to <c>temp/</c>, fsynced, renamed to
/// <c>blocks/&lt;xx&gt;/&lt;id&gt;.blk</c>, and the destination directory is fsynced before
/// <see cref="PutAsync"/> returns <see cref="BlockStorePutStatus.Ok"/>. A crash at any earlier
/// point leaves either nothing or a temporary file that the next start-up deletes.
/// </para>
/// <para>
/// Concurrency: writes and deletes are serialized by one lock. Reads take no lock; because a
/// block becomes visible only through an atomic rename, a reader sees either no block or the
/// whole block.
/// </para>
/// </remarks>
public sealed class BlockStore : IDisposable
{
    private const string SafeIOErrorMessage = "Storage I/O error.";

    private readonly StorageNodeOptions options;
    private readonly IBlockFileSystem fileSystem;
    private readonly ILogger<BlockStore> logger;
    private readonly ConcurrentDictionary<Guid, long> sizes = new();
    private readonly SemaphoreSlim writeLock = new(1, 1);
    private long usedBytes;

    public BlockStore(
        IOptions<StorageNodeOptions> options,
        IBlockFileSystem fileSystem,
        ILogger<BlockStore> logger)
    {
        this.options = options.Value;
        this.fileSystem = fileSystem;
        this.logger = logger;

        DataDirectory = Path.GetFullPath(this.options.DataDirectory);
        BlocksDirectory = Path.Combine(DataDirectory, "blocks");
        TempDirectory = Path.Combine(DataDirectory, "temp");

        EnsureDurableDirectory(DataDirectory);
        EnsureDurableDirectory(BlocksDirectory);
        EnsureDurableDirectory(TempDirectory);

        CleanupTempDirectory();
        ScanExistingBlocks();
    }

    public string DataDirectory { get; }

    public string BlocksDirectory { get; }

    public string TempDirectory { get; }

    public long CapacityBytes => options.CapacityBytes > 0 ? options.CapacityBytes : GetDriveCapacity();

    public long UsedBytes => Interlocked.Read(ref usedBytes);

    public long AvailableBytes => Math.Max(0, CapacityBytes - UsedBytes);

    public int BlockCount => sizes.Count;

    public IReadOnlyCollection<Guid> BlockIds => sizes.Keys.ToArray();

    public bool Contains(Guid blockId) => sizes.ContainsKey(blockId);

    public async Task<BlockStorePutResult> PutAsync(
        Guid blockId,
        byte[] data,
        string expectedChecksum,
        CancellationToken cancellationToken)
    {
        if (blockId == Guid.Empty)
        {
            return new BlockStorePutResult(BlockStorePutStatus.InvalidRequest, "Block id is required.");
        }

        if (data.Length > options.MaxBlockSizeBytes)
        {
            return new BlockStorePutResult(BlockStorePutStatus.InvalidRequest, "Block exceeds the maximum block size.");
        }

        if (!Sha256Checksum.IsValid(expectedChecksum))
        {
            return new BlockStorePutResult(BlockStorePutStatus.ChecksumMismatch, "Checksum is not a valid SHA-256 hex string.");
        }

        if (!Sha256Checksum.Matches(expectedChecksum, data))
        {
            return new BlockStorePutResult(BlockStorePutStatus.ChecksumMismatch, "Block checksum does not match the payload.");
        }

        await writeLock.WaitAsync(cancellationToken);
        try
        {
            if (sizes.ContainsKey(blockId))
            {
                return await CompareWithExistingAsync(blockId, expectedChecksum, cancellationToken);
            }

            if (AvailableBytes < data.Length)
            {
                return new BlockStorePutResult(BlockStorePutStatus.InsufficientSpace, "Storage node has insufficient space.");
            }

            return await WriteDurablyAsync(blockId, data, cancellationToken);
        }
        finally
        {
            writeLock.Release();
        }
    }

    public async Task<BlockStoreGetResult> GetAsync(Guid blockId, CancellationToken cancellationToken)
    {
        byte[]? data;
        try
        {
            data = await fileSystem.ReadFileOrNullAsync(GetBlockPath(blockId), cancellationToken);
        }
        catch (IOException exception)
        {
            StorageNodeLog.BlockReadFailed(logger, blockId, exception);
            return new BlockStoreGetResult(BlockStoreGetStatus.IOError);
        }

        if (data is null)
        {
            if (sizes.ContainsKey(blockId))
            {
                await ForgetIfMissingAsync(blockId, cancellationToken);
            }

            return new BlockStoreGetResult(BlockStoreGetStatus.NotFound);
        }

        // The checksum is computed from the bytes on disk, so corruption is never masked: the
        // caller compares it with the checksum it holds in metadata.
        return new BlockStoreGetResult(
            BlockStoreGetStatus.Ok,
            data,
            Sha256Checksum.Compute(data));
    }

    public async Task<bool> DeleteAsync(Guid blockId, CancellationToken cancellationToken)
    {
        await writeLock.WaitAsync(cancellationToken);
        try
        {
            var path = GetBlockPath(blockId);
            var existed = fileSystem.FileExists(path);
            if (existed)
            {
                fileSystem.DeleteFile(path);
                fileSystem.SyncDirectory(Path.GetDirectoryName(path)!);
            }

            if (sizes.TryRemove(blockId, out var removed))
            {
                Interlocked.Add(ref usedBytes, -removed);
            }

            StorageNodeLog.BlockDeleted(logger, blockId, existed);
            return existed;
        }
        finally
        {
            writeLock.Release();
        }
    }

    public void Dispose() => writeLock.Dispose();

    public string GetBlockPath(Guid blockId)
    {
        var name = blockId.ToString("N");
        return Path.Combine(BlocksDirectory, name[..2], $"{name}.blk");
    }

    /// <summary>
    /// Drops an indexed block whose file was removed outside the store. The check runs under the
    /// write lock: an unlocked read can miss a file that a concurrent write is about to rename
    /// into place, and must not evict the block that write then indexes.
    /// </summary>
    private async Task ForgetIfMissingAsync(Guid blockId, CancellationToken cancellationToken)
    {
        await writeLock.WaitAsync(cancellationToken);
        try
        {
            if (!fileSystem.FileExists(GetBlockPath(blockId)) && sizes.TryRemove(blockId, out var removed))
            {
                Interlocked.Add(ref usedBytes, -removed);
            }
        }
        finally
        {
            writeLock.Release();
        }
    }

    private async Task<BlockStorePutResult> CompareWithExistingAsync(
        Guid blockId,
        string expectedChecksum,
        CancellationToken cancellationToken)
    {
        byte[]? existing;
        try
        {
            existing = await fileSystem.ReadFileOrNullAsync(GetBlockPath(blockId), cancellationToken);
        }
        catch (IOException exception)
        {
            StorageNodeLog.BlockReadFailed(logger, blockId, exception);
            return new BlockStorePutResult(BlockStorePutStatus.IOError, SafeIOErrorMessage);
        }

        return existing is not null && Sha256Checksum.Matches(expectedChecksum, existing)
            ? new BlockStorePutResult(BlockStorePutStatus.Ok, "Block already stored.")
            : new BlockStorePutResult(BlockStorePutStatus.AlreadyExists, "A different block with this id already exists.");
    }

    private async Task<BlockStorePutResult> WriteDurablyAsync(
        Guid blockId,
        byte[] data,
        CancellationToken cancellationToken)
    {
        var finalPath = GetBlockPath(blockId);
        var blockDirectory = Path.GetDirectoryName(finalPath)!;
        var tempPath = Path.Combine(TempDirectory, $"{blockId:N}.tmp");
        var renamed = false;

        try
        {
            EnsureDurableDirectory(blockDirectory);
            await fileSystem.WriteFileAsync(tempPath, data, cancellationToken);
            fileSystem.FlushFile(tempPath);
            fileSystem.MoveFile(tempPath, finalPath);
            renamed = true;
            fileSystem.SyncDirectory(blockDirectory);
        }
        catch (IOException exception)
        {
            // Not acknowledged, so remove whatever reached the disk; a retry then starts clean.
            TryDelete(renamed ? finalPath : tempPath);

            if (IOErrors.IsDiskFull(exception))
            {
                StorageNodeLog.BlockWriteDiskFull(logger, blockId);
                return new BlockStorePutResult(BlockStorePutStatus.InsufficientSpace, "Storage node disk is full.");
            }

            StorageNodeLog.BlockWriteFailed(logger, blockId, exception);
            return new BlockStorePutResult(BlockStorePutStatus.IOError, SafeIOErrorMessage);
        }
        catch
        {
            TryDelete(renamed ? finalPath : tempPath);
            throw;
        }

        sizes[blockId] = data.Length;
        Interlocked.Add(ref usedBytes, data.Length);
        StorageNodeLog.BlockStored(logger, blockId, data.Length);
        return new BlockStorePutResult(BlockStorePutStatus.Ok, "Block stored.");
    }

    /// <summary>
    /// Creates a missing directory, including missing ancestors, and makes each new directory's
    /// entry in its parent durable.
    /// </summary>
    private void EnsureDurableDirectory(string path)
    {
        Stack<string> missing = [];
        for (var current = path; current is not null && !fileSystem.DirectoryExists(current); current = Path.GetDirectoryName(current))
        {
            missing.Push(current);
        }

        if (missing.Count == 0)
        {
            return;
        }

        fileSystem.CreateDirectory(path);
        foreach (var created in missing)
        {
            var parent = Path.GetDirectoryName(created);
            if (parent is not null)
            {
                fileSystem.SyncDirectory(parent);
            }
        }
    }

    private void ScanExistingBlocks()
    {
        foreach (var path in fileSystem.EnumerateFiles(BlocksDirectory, "*.blk", recursive: true))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            if (!Guid.TryParseExact(name, "N", out var blockId))
            {
                continue;
            }

            try
            {
                var size = fileSystem.GetFileLength(path);
                sizes[blockId] = size;
                Interlocked.Add(ref usedBytes, size);
            }
            catch (IOException exception)
            {
                StorageNodeLog.BlockScanError(logger, path, exception);
            }
        }

        StorageNodeLog.BlocksLoaded(logger, sizes.Count, UsedBytes, DataDirectory);
    }

    private void CleanupTempDirectory()
    {
        foreach (var path in fileSystem.EnumerateFiles(TempDirectory, "*.tmp", recursive: false).ToArray())
        {
            TryDelete(path);
        }
    }

    private long GetDriveCapacity()
    {
        try
        {
            return fileSystem.GetAvailableFreeSpace(DataDirectory) + UsedBytes;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    private void TryDelete(string path)
    {
        try
        {
            fileSystem.DeleteFile(path);
        }
        catch (IOException)
        {
            // Best effort: start-up cleanup removes leftover temporary files.
        }
    }
}