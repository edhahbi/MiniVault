namespace MiniVault.Coordinator.Domain.Files;

public sealed class Block
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid FileId { get; set; }

    public int Index { get; set; }

    public int Size { get; set; }

    public string? Checksum { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public FileEntry? File { get; set; }

    public ICollection<BlockReplica> Replicas { get; set; } = [];
}
