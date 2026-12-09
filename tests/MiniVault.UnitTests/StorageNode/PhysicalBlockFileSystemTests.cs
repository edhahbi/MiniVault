using MiniVault.StorageNode.Blocks;

namespace MiniVault.UnitTests.StorageNode;

/// <summary>The native fsync path for directories, which the simulated filesystem cannot cover.</summary>
public sealed class PhysicalBlockFileSystemTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("minivault-fs-");
    private readonly PhysicalBlockFileSystem fileSystem = new();

    public void Dispose() => directory.Delete(recursive: true);

    [Fact]
    public void SyncDirectory_ExistingDirectory_Succeeds()
    {
        var exception = Record.Exception(() => fileSystem.SyncDirectory(directory.FullName));

        Assert.Null(exception);
    }

    [Fact]
    public void SyncDirectory_MissingDirectory_ThrowsIOException()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Directory sync is a no-op on Windows.");
        var missing = Path.Combine(directory.FullName, "missing");

        Assert.Throws<IOException>(() => fileSystem.SyncDirectory(missing));
    }

    [Fact]
    public async Task WriteFlushMove_ProducesFileWithWrittenBytes()
    {
        var temp = Path.Combine(directory.FullName, "block.tmp");
        var final = Path.Combine(directory.FullName, "block.blk");
        var data = new byte[] { 1, 2, 3, 4 };

        await fileSystem.WriteFileAsync(temp, data, TestContext.Current.CancellationToken);
        fileSystem.FlushFile(temp);
        fileSystem.MoveFile(temp, final);
        fileSystem.SyncDirectory(directory.FullName);

        Assert.False(File.Exists(temp));
        Assert.Equal<byte>(data, await File.ReadAllBytesAsync(final, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void MoveFile_DestinationExists_Throws()
    {
        var source = Path.Combine(directory.FullName, "a");
        var destination = Path.Combine(directory.FullName, "b");
        File.WriteAllBytes(source, [1]);
        File.WriteAllBytes(destination, [2]);

        Assert.Throws<IOException>(() => fileSystem.MoveFile(source, destination));
    }

    [Fact]
    public async Task IsDiskFull_RealEnospcFromTheRuntime_IsRecognised()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "/dev/full exists only on Linux.");

        // Every write to /dev/full fails with ENOSPC, exercising the runtime's real errno mapping.
        var exception = await Assert.ThrowsAnyAsync<IOException>(
            () => fileSystem.WriteFileAsync("/dev/full", new byte[128 * 1024], TestContext.Current.CancellationToken));

        Assert.True(IOErrors.IsDiskFull(exception));
    }

    [Fact]
    public void IsDiskFull_OtherIOError_IsNotRecognised()
    {
        Assert.False(IOErrors.IsDiskFull(new IOException("Input/output error", 5)));
    }
}