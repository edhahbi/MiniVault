using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Domain.Files;

public sealed class FileEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OwnerId { get; set; }

    public Guid ParentDirectoryId { get; set; }

    public string Name { get; set; } = string.Empty;

    public long Size { get; set; }

    public string? ContentHash { get; set; }

    public FileStatus Status { get; private set; } = FileStatus.Uploading;

    /// <summary>Row version (PostgreSQL <c>xmin</c>); a concurrent change makes the save fail.</summary>
    public uint Version { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DirectoryEntry? Parent { get; set; }

    public ICollection<Block> Blocks { get; set; } = [];

    public UploadOperation? Upload { get; set; }

    public void MarkAvailable(string contentHash, DateTimeOffset now)
    {
        if (Status != FileStatus.Uploading)
        {
            throw new InvalidStateTransitionException(nameof(FileEntry), Id, Status, FileStatus.Available);
        }

        ContentHash = contentHash;
        Status = FileStatus.Available;
        UpdatedAt = now;
    }

    public void MarkDeleting(DateTimeOffset now)
    {
        if (Status == FileStatus.Deleting)
        {
            return;
        }

        Status = FileStatus.Deleting;
        UpdatedAt = now;
    }
}