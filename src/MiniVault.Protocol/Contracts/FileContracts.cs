namespace MiniVault.Protocol.Contracts;

public sealed record UploadInitiateRequest(string Path, long Size, string? ContentHash);

public sealed record UploadDestination(Guid NodeId, string Host, int Port);

public sealed record UploadBlockPlan(
    Guid BlockId,
    int Index,
    int Size,
    IReadOnlyList<UploadDestination> Destinations);

public sealed record UploadPlanResponse(
    Guid FileId,
    Guid UploadId,
    int BlockSizeBytes,
    IReadOnlyList<UploadBlockPlan> Blocks);

public sealed record BlockAck(Guid BlockId, Guid NodeId, string Checksum, int Size);

public sealed record UploadCompleteRequest(IReadOnlyList<BlockAck> Acks);

public sealed record ReplicaResponse(
    Guid NodeId,
    string Host,
    int Port,
    ReplicaState State,
    NodeStatus NodeStatus,
    DateTimeOffset? VerifiedAt);

public sealed record BlockResponse(
    Guid Id,
    int Index,
    int Size,
    string? Checksum,
    IReadOnlyList<ReplicaResponse> Replicas);

public sealed record FileResponse(
    Guid Id,
    Guid OwnerId,
    string Owner,
    Guid ParentDirectoryId,
    string Path,
    string Name,
    long Size,
    string? ContentHash,
    FileStatus Status,
    DateTimeOffset CreatedAt,
    IReadOnlyList<BlockResponse>? Blocks);

public sealed record DownloadReplica(
    Guid NodeId,
    string Host,
    int Port,
    ReplicaState State,
    NodeStatus NodeStatus);

public sealed record DownloadBlockPlan(
    Guid BlockId,
    int Index,
    int Size,
    string Checksum,
    IReadOnlyList<DownloadReplica> Replicas);

public sealed record DownloadPlanResponse(
    Guid FileId,
    string Name,
    long Size,
    string ContentHash,
    IReadOnlyList<DownloadBlockPlan> Blocks);
