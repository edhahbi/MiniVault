using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Domain.Files;

public sealed class UploadOperation
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid FileId { get; set; }

    public Guid OwnerId { get; set; }

    /// <summary>Client-chosen key, unique per owner (G-04). Null when the client sent none.</summary>
    public string? IdempotencyKey { get; set; }

    /// <summary>SHA-256 of the normalized request, used to detect a key reused for a different request.</summary>
    public string? RequestHash { get; set; }

    public UploadStatus Status { get; private set; } = UploadStatus.Pending;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public string? Error { get; set; }

    public FileEntry? File { get; set; }

    public void MarkCompleted(DateTimeOffset now)
    {
        if (Status != UploadStatus.Pending)
        {
            throw new InvalidStateTransitionException(nameof(UploadOperation), Id, Status, UploadStatus.Completed);
        }

        Status = UploadStatus.Completed;
        CompletedAt = now;
    }
}