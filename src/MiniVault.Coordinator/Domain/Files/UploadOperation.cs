using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Domain.Files;

public sealed class UploadOperation
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid FileId { get; set; }

    public UploadStatus Status { get; set; } = UploadStatus.Pending;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public string? Error { get; set; }

    public FileEntry? File { get; set; }

    public void MarkCompleted(DateTimeOffset now)
    {
        Status = UploadStatus.Completed;
        CompletedAt = now;
    }

    public void MarkFailed(string reason)
    {
        Status = UploadStatus.Failed;
        Error = reason;
    }
}
