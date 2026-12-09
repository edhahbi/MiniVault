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
}

public sealed record BlockStorePutResult(BlockStorePutStatus Status, string? Message = null);

public enum BlockStoreGetStatus
{
    Ok,
    NotFound,
}

public sealed record BlockStoreGetResult(BlockStoreGetStatus Status, byte[]? Data = null, string? Checksum = null);

/// <summary>Local block storage rooted at a data directory.</summary>
public sealed class BlockStore : IDisposable
{
    private readonly StorageNodeOptions options;
    private readonly ILogger<BlockStore> logger;
    private readonly ConcurrentDictionary<Guid, long> sizes = new();
    private readonly SemaphoreSlim writeLock = new(1, 1);
    private long usedBytes;

    public BlockStore(IOptions<StorageNodeOptions> options, ILogger<BlockStore> logger)
    {
        this.options = options.Value;
        this.logger = logger;

        DataDirectory = Path.GetFullPath(this.options.DataDirectory);
        BlocksDirectory = Path.Combine(DataDirectory, "blocks");
        TempDirectory = Path.Combine(DataDirectory, "temp");

        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(BlocksDirectory);
        Directory.CreateDirectory(TempDirectory);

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
                var existing = await ReadBytesOrNullAsync(GetBlockPath(blockId), cancellationToken);
                if (existing is not null && Sha256Checksum.Matches(expectedChecksum, existing))
                {
                    return new BlockStorePutResult(BlockStorePutStatus.Ok, "Block already stored.");
                }

                return new BlockStorePutResult(BlockStorePutStatus.AlreadyExists, "A different block with this id already exists.");
            }

            if (AvailableBytes < data.Length)
            {
                return new BlockStorePutResult(BlockStorePutStatus.InsufficientSpace, "Storage node has insufficient space.");
            }

            var finalPath = GetBlockPath(blockId);
            Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);
            var tempPath = Path.Combine(TempDirectory, $"{blockId:N}.tmp");

            try
            {
                await using (var stream = new FileStream(
                    tempPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 64 * 1024,
                    useAsync: true))
                {
                    await stream.WriteAsync(data, cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                }

                File.Move(tempPath, finalPath);
            }
            catch
            {
                TryDelete(tempPath);
                throw;
            }

            sizes[blockId] = data.Length;
            Interlocked.Add(ref usedBytes, data.Length);
            StorageNodeLog.BlockStored(logger, blockId, data.Length);
            return new BlockStorePutResult(BlockStorePutStatus.Ok, "Block stored.");
        }
        finally
        {
            writeLock.Release();
        }
    }

    public async Task<BlockStoreGetResult> GetAsync(Guid blockId, CancellationToken cancellationToken)
    {
        var path = GetBlockPath(blockId);
        var data = await ReadBytesOrNullAsync(path, cancellationToken);
        if (data is null)
        {
            if (sizes.TryRemove(blockId, out var removed))
            {
                Interlocked.Add(ref usedBytes, -removed);
            }

            return new BlockStoreGetResult(BlockStoreGetStatus.NotFound);
        }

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
            var existed = File.Exists(path);
            if (existed)
            {
                File.Delete(path);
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

    private void ScanExistingBlocks()
    {
        foreach (var path in Directory.EnumerateFiles(BlocksDirectory, "*.blk", SearchOption.AllDirectories))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            if (!Guid.TryParseExact(name, "N", out var blockId))
            {
                continue;
            }

            try
            {
                var size = new FileInfo(path).Length;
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
        foreach (var path in Directory.EnumerateFiles(TempDirectory, "*.tmp", SearchOption.TopDirectoryOnly))
        {
            TryDelete(path);
        }
    }

    private long GetDriveCapacity()
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(DataDirectory) ?? DataDirectory);
            return drive.AvailableFreeSpace + UsedBytes;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    private static async Task<byte[]?> ReadBytesOrNullAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            return await File.ReadAllBytesAsync(path, cancellationToken);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Best effort cleanup.
        }
    }
}