using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MiniVault.Protocol.Checksums;
using MiniVault.StorageNode.Blocks;
using MiniVault.StorageNode.Configuration;

namespace MiniVault.UnitTests.StorageNode;

/// <summary>
/// Power loss, crashes and I/O faults, using a filesystem that discards every write that was not
/// flushed and every directory change that was not synced (ADR-0007, G-01).
/// </summary>
public sealed class BlockStoreDurabilityTests
{
    private const string DataDirectory = "/vault/node-1";
    private const int EIO = 5;
    private const int ENOSPC = 28;

    private readonly SimulatedPowerLossFileSystem fileSystem = new();

    [Fact]
    public async Task PutAsync_AcknowledgedBlock_SurvivesPowerLoss()
    {
        var (id, data, checksum) = NewBlock(4096);
        using (var store = CreateStore())
        {
            var put = await store.PutAsync(id, data, checksum, TestContext.Current.CancellationToken);
            Assert.Equal(BlockStorePutStatus.Ok, put.Status);
        }

        fileSystem.PowerLoss();
        using var restarted = CreateStore();
        var get = await restarted.GetAsync(id, TestContext.Current.CancellationToken);

        Assert.True(restarted.Contains(id));
        Assert.Equal(BlockStoreGetStatus.Ok, get.Status);
        Assert.Equal<byte>(data, get.Data!);
    }

    [Fact]
    public async Task PutAsync_PowerLossBeforeContentIsFlushed_ExposesNothingAfterRestart()
    {
        var (id, data, checksum) = NewBlock(4096);
        using (var store = CreateStore())
        {
            fileSystem.OnOperation = (operation, _) =>
            {
                if (operation == "flush")
                {
                    throw new SimulatedCrashException();
                }
            };

            await Assert.ThrowsAsync<SimulatedCrashException>(
                () => store.PutAsync(id, data, checksum, TestContext.Current.CancellationToken));
        }

        fileSystem.OnOperation = null;
        fileSystem.PowerLoss();
        using var restarted = CreateStore();

        Assert.False(restarted.Contains(id));
        Assert.Empty(fileSystem.EnumerateFiles(restarted.TempDirectory, "*.tmp", recursive: false));
        Assert.Empty(fileSystem.EnumerateFiles(restarted.BlocksDirectory, "*.blk", recursive: true));
    }

    [Fact]
    public async Task PutAsync_DirectorySyncFails_IsNotAcknowledgedAndRetrySucceeds()
    {
        using var store = CreateStore();
        var (id, data, checksum) = NewBlock(4096);
        var blockDirectory = Path.GetDirectoryName(store.GetBlockPath(id))!;
        fileSystem.OnOperation = (operation, path) =>
        {
            if (operation == "syncdir" && path == blockDirectory)
            {
                throw new IOException("Input/output error", EIO);
            }
        };

        var failed = await store.PutAsync(id, data, checksum, TestContext.Current.CancellationToken);
        fileSystem.OnOperation = null;
        var retried = await store.PutAsync(id, data, checksum, TestContext.Current.CancellationToken);
        fileSystem.PowerLoss();
        using var restarted = CreateStore();

        Assert.Equal(BlockStorePutStatus.IOError, failed.Status);
        Assert.Equal(BlockStorePutStatus.Ok, retried.Status);
        Assert.True(restarted.Contains(id));
    }

    [Fact]
    public async Task DeleteAsync_AcknowledgedDelete_SurvivesPowerLoss()
    {
        var (id, data, checksum) = NewBlock(2048);
        using (var store = CreateStore())
        {
            await store.PutAsync(id, data, checksum, TestContext.Current.CancellationToken);
            Assert.True(await store.DeleteAsync(id, TestContext.Current.CancellationToken));
        }

        fileSystem.PowerLoss();
        using var restarted = CreateStore();

        Assert.False(restarted.Contains(id));
        Assert.Equal(BlockStoreGetStatus.NotFound, (await restarted.GetAsync(id, TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task PutAsync_DiskFull_ReturnsInsufficientSpaceAndLeavesNoTemporaryFile()
    {
        using var store = CreateStore();
        var (id, data, checksum) = NewBlock(4096);
        fileSystem.OnOperation = (operation, _) =>
        {
            if (operation == "flush")
            {
                throw new IOException("No space left on device", ENOSPC);
            }
        };

        var put = await store.PutAsync(id, data, checksum, TestContext.Current.CancellationToken);

        Assert.Equal(BlockStorePutStatus.InsufficientSpace, put.Status);
        Assert.False(store.Contains(id));
        Assert.Empty(fileSystem.EnumerateFiles(store.TempDirectory, "*.tmp", recursive: false));
    }

    [Fact]
    public async Task PutAsync_IOError_ReturnsIOErrorWithoutExposingPaths()
    {
        using var store = CreateStore();
        var (id, data, checksum) = NewBlock(4096);
        fileSystem.OnOperation = (operation, path) =>
        {
            if (operation == "write")
            {
                throw new IOException($"Input/output error writing '{path}'", EIO);
            }
        };

        var put = await store.PutAsync(id, data, checksum, TestContext.Current.CancellationToken);

        Assert.Equal(BlockStorePutStatus.IOError, put.Status);
        Assert.DoesNotContain(DataDirectory, put.Message, StringComparison.Ordinal);
        Assert.False(store.Contains(id));
    }

    [Fact]
    public async Task GetAsync_IOError_ReturnsIOError()
    {
        using var store = CreateStore();
        var (id, data, checksum) = NewBlock(4096);
        await store.PutAsync(id, data, checksum, TestContext.Current.CancellationToken);
        fileSystem.OnOperation = (operation, _) =>
        {
            if (operation == "read")
            {
                throw new IOException("Input/output error", EIO);
            }
        };

        var get = await store.GetAsync(id, TestContext.Current.CancellationToken);

        Assert.Equal(BlockStoreGetStatus.IOError, get.Status);
        Assert.Null(get.Data);
    }

    [Fact]
    public async Task PutAsync_CancelledDuringWrite_RemovesTemporaryFile()
    {
        using var store = CreateStore();
        var (id, data, checksum) = NewBlock(4096);
        fileSystem.OnOperation = (operation, _) =>
        {
            if (operation == "flush")
            {
                throw new OperationCanceledException();
            }
        };

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => store.PutAsync(id, data, checksum, TestContext.Current.CancellationToken));

        Assert.False(store.Contains(id));
        Assert.Empty(fileSystem.EnumerateFiles(store.TempDirectory, "*.tmp", recursive: false));
    }

    private BlockStore CreateStore() =>
        new(
            Options.Create(new StorageNodeOptions { DataDirectory = DataDirectory, CapacityBytes = 1L << 30 }),
            fileSystem,
            NullLogger<BlockStore>.Instance);

    private static (Guid Id, byte[] Data, string Checksum) NewBlock(int size)
    {
        var data = new byte[size];
        Random.Shared.NextBytes(data);
        return (Guid.NewGuid(), data, Sha256Checksum.Compute(data));
    }

    private sealed class SimulatedCrashException : Exception;
}