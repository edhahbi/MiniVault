namespace MiniVault.StorageNode.Blocks;

/// <summary>
/// The filesystem operations the block store relies on, with explicit durability steps.
/// A write is durable only after <see cref="FlushFile"/> for its content and
/// <see cref="SyncDirectory"/> for the directory that holds its name (ADR-0007).
/// </summary>
public interface IBlockFileSystem
{
    bool DirectoryExists(string path);

    /// <summary>Creates the directory if it is missing. Not durable until the parent is synced.</summary>
    void CreateDirectory(string path);

    IEnumerable<string> EnumerateFiles(string directory, string searchPattern, bool recursive);

    bool FileExists(string path);

    long GetFileLength(string path);

    /// <summary>Returns the file's bytes, or <see langword="null"/> when the file does not exist.</summary>
    Task<byte[]?> ReadFileOrNullAsync(string path, CancellationToken cancellationToken);

    /// <summary>Creates or truncates the file and writes the data. Not durable until flushed.</summary>
    Task WriteFileAsync(string path, ReadOnlyMemory<byte> data, CancellationToken cancellationToken);

    /// <summary>Forces the file's content to stable storage (fsync).</summary>
    void FlushFile(string path);

    /// <summary>Renames a file; fails when the destination exists. Not durable until the directories are synced.</summary>
    void MoveFile(string sourcePath, string destinationPath);

    /// <summary>Deletes the file if it exists. Not durable until the directory is synced.</summary>
    void DeleteFile(string path);

    /// <summary>Forces the directory's entries (creates, renames, deletes) to stable storage.</summary>
    void SyncDirectory(string path);

    long GetAvailableFreeSpace(string path);
}