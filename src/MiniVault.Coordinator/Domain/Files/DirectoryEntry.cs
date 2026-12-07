namespace MiniVault.Coordinator.Domain.Files;

public sealed class DirectoryEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OwnerId { get; set; }

    public Guid? ParentDirectoryId { get; set; }

    public string Name { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DirectoryEntry? Parent { get; set; }

    public ICollection<DirectoryEntry> Children { get; set; } = [];

    public ICollection<FileEntry> Files { get; set; } = [];
}
