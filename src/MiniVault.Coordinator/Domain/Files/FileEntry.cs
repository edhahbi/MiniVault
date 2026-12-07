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

    public FileStatus Status { get; set; } = FileStatus.Uploading;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DirectoryEntry? Parent { get; set; }

    public ICollection<Block> Blocks { get; set; } = [];

    public UploadOperation? Upload { get; set; }

    public void MarkAvailable(string contentHash, DateTimeOffset now)
    {
        if (Status != FileStatus.Uploading)
        {
            throw new InvalidOperationException($"Cannot make a file available while it is {Status}.");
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

    public void MarkFailed(string? reason, DateTimeOffset now)
    {
        if (Status is FileStatus.Available or FileStatus.Deleting)
        {
            throw new InvalidOperationException($"Cannot fail a file while it is {Status}.");
        }

        Status = FileStatus.Failed;
        UpdatedAt = now;
    }
}
