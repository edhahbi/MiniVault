using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MiniVault.Protocol.Checksums;
using MiniVault.StorageNode.Blocks;
using MiniVault.StorageNode.Configuration;

namespace MiniVault.UnitTests.StorageNode;

/// <summary>Block store behaviour against the real local filesystem.</summary>
public sealed class BlockStoreTests : IDisposable
{
    private readonly DirectoryInfo dataDirectory = Directory.CreateTempSubdirectory("minivault-blockstore-");

    public void Dispose() => dataDirectory.Delete(recursive: true);

    [Fact]
    public async Task PutAsync_ThenGetAsync_ReturnsSameBytesAndChecksum()
    {
        using var store = CreateStore();
        var (id, data, checksum) = NewBlock(64 * 1024);

        var put = await store.PutAsync(id, data, checksum, TestContext.Current.CancellationToken);
        var get = await store.GetAsync(id, TestContext.Current.CancellationToken);

        Assert.Equal(BlockStorePutStatus.Ok, put.Status);
        Assert.Equal(BlockStoreGetStatus.Ok, get.Status);
        Assert.Equal<byte>(data, get.Data!);
        Assert.Equal(checksum, get.Checksum);
        Assert.Equal(data.Length, store.UsedBytes);
    }

    [Fact]
    public async Task PutAsync_ChecksumMismatch_IsRejectedAndNothingIsStored()
    {
        using var store = CreateStore();
        var (id, data, _) = NewBlock(1024);
        var wrongChecksum = Sha256Checksum.Compute(new byte[] { 1, 2, 3 });

        var put = await store.PutAsync(id, data, wrongChecksum, TestContext.Current.CancellationToken);

        Assert.Equal(BlockStorePutStatus.ChecksumMismatch, put.Status);
        Assert.False(store.Contains(id));
        Assert.Empty(Directory.EnumerateFiles(store.DataDirectory, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task PutAsync_BlockLargerThanMaximum_IsRejectedBeforeWriting()
    {
        using var store = CreateStore(maxBlockSizeBytes: 1024);
        var (id, data, checksum) = NewBlock(1025);

        var put = await store.PutAsync(id, data, checksum, TestContext.Current.CancellationToken);

        Assert.Equal(BlockStorePutStatus.InvalidRequest, put.Status);
        Assert.False(store.Contains(id));
    }

    [Fact]
    public async Task PutAsync_SameBlockTwice_IsIdempotentAndCountedOnce()
    {
        using var store = CreateStore();
        var (id, data, checksum) = NewBlock(4096);

        await store.PutAsync(id, data, checksum, TestContext.Current.CancellationToken);
        var second = await store.PutAsync(id, data, checksum, TestContext.Current.CancellationToken);

        Assert.Equal(BlockStorePutStatus.Ok, second.Status);
        Assert.Equal(data.Length, store.UsedBytes);
        Assert.Equal(1, store.BlockCount);
    }

    [Fact]
    public async Task PutAsync_DifferentBytesForExistingId_ReturnsAlreadyExistsAndKeepsOriginal()
    {
        using var store = CreateStore();
        var (id, original, originalChecksum) = NewBlock(4096);
        var (_, other, otherChecksum) = NewBlock(4096);
        await store.PutAsync(id, original, originalChecksum, TestContext.Current.CancellationToken);

        var put = await store.PutAsync(id, other, otherChecksum, TestContext.Current.CancellationToken);
        var get = await store.GetAsync(id, TestContext.Current.CancellationToken);

        Assert.Equal(BlockStorePutStatus.AlreadyExists, put.Status);
        Assert.Equal<byte>(original, get.Data!);
    }

    [Fact]
    public async Task PutAsync_ExceedsConfiguredCapacity_ReturnsInsufficientSpace()
    {
        using var store = CreateStore(capacityBytes: 6000);
        var (firstId, first, firstChecksum) = NewBlock(4096);
        var (secondId, second, secondChecksum) = NewBlock(4096);
        await store.PutAsync(firstId, first, firstChecksum, TestContext.Current.CancellationToken);

        var put = await store.PutAsync(secondId, second, secondChecksum, TestContext.Current.CancellationToken);

        Assert.Equal(BlockStorePutStatus.InsufficientSpace, put.Status);
        Assert.False(store.Contains(secondId));
    }

    [Fact]
    public async Task PutAsync_CancelledToken_ThrowsAndStoresNothing()
    {
        using var store = CreateStore();
        var (id, data, checksum) = NewBlock(1024);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store.PutAsync(id, data, checksum, cancelled.Token));

        Assert.False(store.Contains(id));
        Assert.Empty(Directory.EnumerateFiles(store.DataDirectory, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Restart_PreservesStoredBlocks()
    {
        var (id, data, checksum) = NewBlock(8192);
        using (var store = CreateStore())
        {
            await store.PutAsync(id, data, checksum, TestContext.Current.CancellationToken);
        }

        using var restarted = CreateStore();
        var get = await restarted.GetAsync(id, TestContext.Current.CancellationToken);

        Assert.True(restarted.Contains(id));
        Assert.Equal(data.Length, restarted.UsedBytes);
        Assert.Equal<byte>(data, get.Data!);
    }

    [Fact]
    public void Restart_WithLeftoverTemporaryFiles_DeletesThemAndDoesNotExposeThem()
    {
        var id = Guid.NewGuid();
        var tempDirectory = Directory.CreateDirectory(Path.Combine(dataDirectory.FullName, "temp"));
        File.WriteAllBytes(Path.Combine(tempDirectory.FullName, $"{id:N}.tmp"), new byte[512]);

        using var store = CreateStore();

        Assert.False(store.Contains(id));
        Assert.Equal(0, store.BlockCount);
        Assert.Empty(Directory.EnumerateFiles(store.TempDirectory));
    }

    [Fact]
    public async Task GetAsync_BytesCorruptedOnDisk_ReturnsChecksumOfActualBytes()
    {
        using var store = CreateStore();
        var (id, data, checksum) = NewBlock(4096);
        await store.PutAsync(id, data, checksum, TestContext.Current.CancellationToken);
        var corrupted = data.ToArray();
        corrupted[100] ^= 0xFF;
        await File.WriteAllBytesAsync(store.GetBlockPath(id), corrupted, TestContext.Current.CancellationToken);

        var get = await store.GetAsync(id, TestContext.Current.CancellationToken);

        Assert.Equal(BlockStoreGetStatus.Ok, get.Status);
        Assert.NotEqual(checksum, get.Checksum);
        Assert.False(Sha256Checksum.Matches(checksum, get.Data!));
    }

    [Fact]
    public async Task DeleteAsync_RemovesBlock_AndSecondDeleteReportsAbsent()
    {
        using var store = CreateStore();
        var (id, data, checksum) = NewBlock(2048);
        await store.PutAsync(id, data, checksum, TestContext.Current.CancellationToken);

        var first = await store.DeleteAsync(id, TestContext.Current.CancellationToken);
        var second = await store.DeleteAsync(id, TestContext.Current.CancellationToken);
        var get = await store.GetAsync(id, TestContext.Current.CancellationToken);

        Assert.True(first);
        Assert.False(second);
        Assert.Equal(BlockStoreGetStatus.NotFound, get.Status);
        Assert.Equal(0, store.UsedBytes);
    }

    [Fact]
    public async Task PutAsync_ConcurrentDifferentBytesForOneId_ExactlyOneWinsAndBlockIsIntact()
    {
        using var store = CreateStore();
        var id = Guid.NewGuid();
        var candidates = Enumerable.Range(0, 8).Select(_ => NewBlock(256 * 1024)).ToArray();

        var results = await Task.WhenAll(candidates.Select(candidate => Task.Run(
            () => store.PutAsync(id, candidate.Data, candidate.Checksum, TestContext.Current.CancellationToken),
            TestContext.Current.CancellationToken)));
        var get = await store.GetAsync(id, TestContext.Current.CancellationToken);

        var winner = Assert.Single(results, result => result.Status == BlockStorePutStatus.Ok);
        Assert.All(results.Where(result => result != winner), result => Assert.Equal(BlockStorePutStatus.AlreadyExists, result.Status));
        Assert.Contains(candidates, candidate => candidate.Checksum == get.Checksum);
        Assert.Equal(256 * 1024, store.UsedBytes);
    }

    [Fact]
    public async Task GetAsync_DuringConcurrentWrites_NeverReturnsAPartialBlock()
    {
        using var store = CreateStore();
        var blocks = Enumerable.Range(0, 16).Select(_ => NewBlock(512 * 1024)).ToArray();
        var expected = blocks.ToDictionary(block => block.Id, block => block.Checksum);
        using var writersDone = new CancellationTokenSource();

        var readers = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            var observed = 0;
            while (!writersDone.IsCancellationRequested)
            {
                foreach (var block in blocks)
                {
                    var get = await store.GetAsync(block.Id, TestContext.Current.CancellationToken);
                    if (get.Status == BlockStoreGetStatus.Ok)
                    {
                        Assert.Equal(expected[block.Id], get.Checksum);
                        observed++;
                    }
                }
            }

            return observed;
        }, TestContext.Current.CancellationToken)).ToArray();

        await Task.WhenAll(blocks.Select(block => Task.Run(
            () => store.PutAsync(block.Id, block.Data, block.Checksum, TestContext.Current.CancellationToken),
            TestContext.Current.CancellationToken)));
        await writersDone.CancelAsync();
        await Task.WhenAll(readers);

        Assert.Equal(blocks.Length, store.BlockCount);
    }

    private BlockStore CreateStore(long capacityBytes = 64L * 1024 * 1024, int maxBlockSizeBytes = 4 * 1024 * 1024) =>
        new(
            Options.Create(new StorageNodeOptions
            {
                DataDirectory = dataDirectory.FullName,
                CapacityBytes = capacityBytes,
                MaxBlockSizeBytes = maxBlockSizeBytes,
            }),
            new PhysicalBlockFileSystem(),
            NullLogger<BlockStore>.Instance);

    private static (Guid Id, byte[] Data, string Checksum) NewBlock(int size)
    {
        var data = new byte[size];
        Random.Shared.NextBytes(data);
        return (Guid.NewGuid(), data, Sha256Checksum.Compute(data));
    }
}