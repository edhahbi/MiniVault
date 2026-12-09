namespace MiniVault.StorageNode;

/// <summary>Source-generated log messages for the storage node.</summary>
internal static partial class StorageNodeLog
{
    [LoggerMessage(EventId = 1001, Level = LogLevel.Information, Message = "Storage node {NodeId} listening on TCP port {Port}.")]
    public static partial void Listening(ILogger logger, Guid nodeId, int port);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Information, Message = "Loaded {BlockCount} local blocks using {UsedBytes} bytes from {DataDirectory}.")]
    public static partial void BlocksLoaded(ILogger logger, int blockCount, long usedBytes, string dataDirectory);

    [LoggerMessage(EventId = 1003, Level = LogLevel.Information, Message = "Configured node id {NodeId}.")]
    public static partial void NodeIdConfigured(ILogger logger, Guid nodeId);

    [LoggerMessage(EventId = 1004, Level = LogLevel.Information, Message = "Loaded node id {NodeId} from {Path}.")]
    public static partial void NodeIdLoaded(ILogger logger, Guid nodeId, string path);

    [LoggerMessage(EventId = 1005, Level = LogLevel.Information, Message = "Generated node id {NodeId} and persisted it to {Path}.")]
    public static partial void NodeIdGenerated(ILogger logger, Guid nodeId, string path);

    [LoggerMessage(EventId = 1006, Level = LogLevel.Warning, Message = "Node id file {Path} is invalid; generating a new id.")]
    public static partial void InvalidNodeIdFile(ILogger logger, string path);

    [LoggerMessage(EventId = 1007, Level = LogLevel.Information, Message = "Registered with Coordinator at {CoordinatorUrl}. Replication factor {ReplicationFactor}, block size {BlockSizeBytes}.")]
    public static partial void Registered(ILogger logger, string coordinatorUrl, int replicationFactor, int blockSizeBytes);

    [LoggerMessage(EventId = 1008, Level = LogLevel.Warning, Message = "Registration with Coordinator at {CoordinatorUrl} failed; retrying.")]
    public static partial void RegistrationFailed(ILogger logger, string coordinatorUrl, Exception exception);

    [LoggerMessage(EventId = 1009, Level = LogLevel.Warning, Message = "Heartbeat for node {NodeId} failed; will retry.")]
    public static partial void HeartbeatFailed(ILogger logger, Guid nodeId, Exception exception);

    [LoggerMessage(EventId = 1010, Level = LogLevel.Information, Message = "Stored block {BlockId} ({Size} bytes).")]
    public static partial void BlockStored(ILogger logger, Guid blockId, long size);

    [LoggerMessage(EventId = 1011, Level = LogLevel.Warning, Message = "Rejected block {BlockId}: checksum mismatch.")]
    public static partial void BlockChecksumMismatch(ILogger logger, Guid blockId);

    [LoggerMessage(EventId = 1012, Level = LogLevel.Warning, Message = "Block {BlockId} is not stored on this node.")]
    public static partial void BlockNotFound(ILogger logger, Guid blockId);

    [LoggerMessage(EventId = 1013, Level = LogLevel.Information, Message = "Deleted block {BlockId} (existed: {Existed}).")]
    public static partial void BlockDeleted(ILogger logger, Guid blockId, bool existed);

    [LoggerMessage(EventId = 1014, Level = LogLevel.Information, Message = "Copying block {BlockId} to {Destination}.")]
    public static partial void CopyStarted(ILogger logger, Guid blockId, string destination);

    [LoggerMessage(EventId = 1015, Level = LogLevel.Information, Message = "Copied block {BlockId} to {Destination}.")]
    public static partial void CopySucceeded(ILogger logger, Guid blockId, string destination);

    [LoggerMessage(EventId = 1016, Level = LogLevel.Warning, Message = "Copy of block {BlockId} to {Destination} failed: {Reason}.")]
    public static partial void CopyFailed(ILogger logger, Guid blockId, string destination, string reason);

    [LoggerMessage(EventId = 1017, Level = LogLevel.Warning, Message = "Rejected {Command} from {Remote}: invalid cluster secret.")]
    public static partial void UnauthorizedCommand(ILogger logger, string command, string remote);

    [LoggerMessage(EventId = 1018, Level = LogLevel.Warning, Message = "Connection limit reached; rejecting {Remote}.")]
    public static partial void ConnectionLimitReached(ILogger logger, string remote);

    [LoggerMessage(EventId = 1019, Level = LogLevel.Debug, Message = "Connection from {Remote} closed: {Reason}.")]
    public static partial void ConnectionClosed(ILogger logger, string remote, string reason);

    [LoggerMessage(EventId = 1020, Level = LogLevel.Error, Message = "Unhandled error while serving {Remote}.")]
    public static partial void ConnectionError(ILogger logger, string remote, Exception exception);

    [LoggerMessage(EventId = 1021, Level = LogLevel.Warning, Message = "Rejected malformed frame: {Reason}.")]
    public static partial void MalformedFrame(ILogger logger, string reason);

    [LoggerMessage(EventId = 1022, Level = LogLevel.Warning, Message = "Block {BlockId} exceeds the configured maximum block size.")]
    public static partial void BlockTooLarge(ILogger logger, Guid blockId);

    [LoggerMessage(EventId = 1023, Level = LogLevel.Warning, Message = "Rejected copy destination {Destination}: {Reason}.")]
    public static partial void InvalidCopyDestination(ILogger logger, string destination, string reason);

    [LoggerMessage(EventId = 1024, Level = LogLevel.Warning, Message = "Coordinator request {Path} failed with status {StatusCode}: {Body}.")]
    public static partial void CoordinatorRequestFailed(ILogger logger, string path, int statusCode, string body);

    [LoggerMessage(EventId = 1025, Level = LogLevel.Warning, Message = "Coordinator request {Path} could not be completed.")]
    public static partial void CoordinatorUnreachable(ILogger logger, string path, Exception exception);

    [LoggerMessage(EventId = 1026, Level = LogLevel.Information, Message = "Coordinator requested registration for node {NodeId}.")]
    public static partial void RegistrationRequested(ILogger logger, Guid nodeId);

    [LoggerMessage(EventId = 1027, Level = LogLevel.Information, Message = "Heartbeat interval set to {IntervalSeconds} seconds by the Coordinator.")]
    public static partial void HeartbeatIntervalUpdated(ILogger logger, int intervalSeconds);

    [LoggerMessage(EventId = 1028, Level = LogLevel.Warning, Message = "Failed to scan block file {Path}.")]
    public static partial void BlockScanError(ILogger logger, string path, Exception exception);

    [LoggerMessage(EventId = 1029, Level = LogLevel.Error, Message = "Writing block {BlockId} failed with an I/O error.")]
    public static partial void BlockWriteFailed(ILogger logger, Guid blockId, Exception exception);

    [LoggerMessage(EventId = 1030, Level = LogLevel.Warning, Message = "Writing block {BlockId} failed: the disk is full.")]
    public static partial void BlockWriteDiskFull(ILogger logger, Guid blockId);

    [LoggerMessage(EventId = 1031, Level = LogLevel.Error, Message = "Reading block {BlockId} failed with an I/O error.")]
    public static partial void BlockReadFailed(ILogger logger, Guid blockId, Exception exception);
}