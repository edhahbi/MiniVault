using System.ComponentModel;
using System.Text;

namespace MiniVault.StorageNode.Blocks;

/// <summary>
/// The real local filesystem. Durability relies on POSIX fsync semantics for files and
/// directories (Linux ext4, xfs, btrfs). On Windows, directory sync is a no-op because NTFS
/// journals directory changes; Windows is not a supported production platform.
/// </summary>
public sealed class PhysicalBlockFileSystem : IBlockFileSystem
{
    private const int BufferSize = 64 * 1024;

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public IEnumerable<string> EnumerateFiles(string directory, string searchPattern, bool recursive) =>
        Directory.EnumerateFiles(
            directory,
            searchPattern,
            recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);

    public bool FileExists(string path) => File.Exists(path);

    public long GetFileLength(string path) => new FileInfo(path).Length;

    public async Task<byte[]?> ReadFileOrNullAsync(string path, CancellationToken cancellationToken)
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

    public async Task WriteFileAsync(string path, ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            BufferSize,
            useAsync: true);
        await stream.WriteAsync(data, cancellationToken);
    }

    public void FlushFile(string path)
    {
        // fsync applies to the file, not the descriptor, so a fresh handle flushes earlier writes.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        stream.Flush(flushToDisk: true);
    }

    public void MoveFile(string sourcePath, string destinationPath) =>
        File.Move(sourcePath, destinationPath, overwrite: false);

    public void DeleteFile(string path) => File.Delete(path);

    public void SyncDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var nullTerminatedPath = Encoding.UTF8.GetBytes(path + '\0');
        var descriptor = NativeMethods.Open(nullTerminatedPath, NativeMethods.ReadOnly);
        if (descriptor < 0)
        {
            throw CreateIOException("open", path);
        }

        try
        {
            if (NativeMethods.Fsync(descriptor) != 0)
            {
                throw CreateIOException("fsync", path);
            }
        }
        finally
        {
            _ = NativeMethods.Close(descriptor);
        }
    }

    public long GetAvailableFreeSpace(string path) =>
        new DriveInfo(Path.GetPathRoot(path) ?? path).AvailableFreeSpace;

    private static IOException CreateIOException(string operation, string path)
    {
        var errno = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
        return new IOException(
            $"{operation} failed for directory '{path}': {new Win32Exception(errno).Message}",
            errno);
    }
}