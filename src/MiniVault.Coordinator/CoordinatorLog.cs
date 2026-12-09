using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator;

/// <summary>Source-generated log messages for the Coordinator.</summary>
internal static partial class CoordinatorLog
{
    [LoggerMessage(EventId = 2001, Level = LogLevel.Information, Message = "Seeded administrator user {UserId}.")]
    public static partial void AdminSeeded(ILogger logger, Guid userId);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Information, Message = "Registered user {UserId}.")]
    public static partial void UserRegistered(ILogger logger, Guid userId);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Information, Message = "Storage node {NodeId} registered at {Host}:{Port} with {BlockCount} blocks.")]
    public static partial void NodeRegistered(ILogger logger, Guid nodeId, string host, int port, int blockCount);

    [LoggerMessage(EventId = 2004, Level = LogLevel.Information, Message = "Storage node {NodeId} changed state from {OldStatus} to {NewStatus}.")]
    public static partial void NodeStatusChanged(ILogger logger, Guid nodeId, NodeStatus oldStatus, NodeStatus newStatus);

    [LoggerMessage(EventId = 2005, Level = LogLevel.Warning, Message = "Heartbeat from unknown node {NodeId}; registration required.")]
    public static partial void UnknownNodeHeartbeat(ILogger logger, Guid nodeId);

    [LoggerMessage(EventId = 2006, Level = LogLevel.Information, Message = "Upload {UploadId} initiated for file {FileId} ({BlockCount} blocks).")]
    public static partial void UploadInitiated(ILogger logger, Guid uploadId, Guid fileId, int blockCount);

    [LoggerMessage(EventId = 2007, Level = LogLevel.Information, Message = "Upload {UploadId} completed for file {FileId}.")]
    public static partial void UploadCompleted(ILogger logger, Guid uploadId, Guid fileId);

    [LoggerMessage(EventId = 2008, Level = LogLevel.Warning, Message = "Upload {UploadId} for file {FileId} is incomplete: {Reason}.")]
    public static partial void UploadIncomplete(ILogger logger, Guid uploadId, Guid fileId, string reason);

    [LoggerMessage(EventId = 2009, Level = LogLevel.Information, Message = "File {FileId} marked for deletion.")]
    public static partial void FileDeleting(ILogger logger, Guid fileId);

    [LoggerMessage(EventId = 2010, Level = LogLevel.Information, Message = "File {FileId} deleted from metadata.")]
    public static partial void FileDeleted(ILogger logger, Guid fileId);

    [LoggerMessage(EventId = 2011, Level = LogLevel.Warning, Message = "Replica {BlockId} on node {NodeId} could not be deleted; queued for retry.")]
    public static partial void DeletionQueued(ILogger logger, Guid blockId, Guid nodeId);

    [LoggerMessage(EventId = 2012, Level = LogLevel.Information, Message = "Repair of block {BlockId} from node {SourceNodeId} to node {DestinationNodeId} started.")]
    public static partial void RepairStarted(ILogger logger, Guid blockId, Guid sourceNodeId, Guid destinationNodeId);

    [LoggerMessage(EventId = 2013, Level = LogLevel.Information, Message = "Repair of block {BlockId} to node {DestinationNodeId} completed.")]
    public static partial void RepairCompleted(ILogger logger, Guid blockId, Guid destinationNodeId);

    [LoggerMessage(EventId = 2014, Level = LogLevel.Warning, Message = "Repair of block {BlockId} to node {DestinationNodeId} failed: {Reason}.")]
    public static partial void RepairFailed(ILogger logger, Guid blockId, Guid destinationNodeId, string reason);

    [LoggerMessage(EventId = 2015, Level = LogLevel.Error, Message = "Block {BlockId} of file {FileId} has no healthy replicas.")]
    public static partial void BlockLost(ILogger logger, Guid blockId, Guid fileId);

    [LoggerMessage(EventId = 2016, Level = LogLevel.Information, Message = "Cleaned up stale upload {UploadId} for file {FileId}.")]
    public static partial void StaleUploadCleaned(ILogger logger, Guid uploadId, Guid fileId);

    [LoggerMessage(EventId = 2017, Level = LogLevel.Information, Message = "Processed pending deletion of block {BlockId} on node {NodeId}.")]
    public static partial void PendingDeletionProcessed(ILogger logger, Guid blockId, Guid nodeId);

    [LoggerMessage(EventId = 2018, Level = LogLevel.Warning, Message = "Pending deletion of block {BlockId} on node {NodeId} failed: {Reason}.")]
    public static partial void PendingDeletionFailed(ILogger logger, Guid blockId, Guid nodeId, string reason);

    [LoggerMessage(EventId = 2019, Level = LogLevel.Error, Message = "Background service {ServiceName} failed.")]
    public static partial void BackgroundServiceFailed(ILogger logger, string serviceName, Exception exception);

    [LoggerMessage(EventId = 2020, Level = LogLevel.Warning, Message = "Dashboard broadcast failed.")]
    public static partial void BroadcastFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 2021, Level = LogLevel.Warning, Message = "Storage node request to {Host}:{Port} failed: {Reason}.")]
    public static partial void NodeRequestFailed(ILogger logger, string host, int port, string reason);

    [LoggerMessage(EventId = 2022, Level = LogLevel.Information, Message = "Database migrations applied.")]
    public static partial void MigrationsApplied(ILogger logger);

    [LoggerMessage(EventId = 2023, Level = LogLevel.Information, Message = "Streamed upload completed for file {FileId} ({Size} bytes, {BlockCount} blocks).")]
    public static partial void StreamUploadCompleted(ILogger logger, Guid fileId, long size, int blockCount);

    [LoggerMessage(EventId = 2024, Level = LogLevel.Information, Message = "Streamed download completed for file {FileId} ({Size} bytes, {BlockCount} blocks).")]
    public static partial void StreamDownloadCompleted(ILogger logger, Guid fileId, long size, int blockCount);

    [LoggerMessage(EventId = 2025, Level = LogLevel.Warning, Message = "Rejected registration of node {NodeId}: it accepts blocks up to {NodeMaxBlockSizeBytes} bytes but the cluster block size is {ClusterBlockSizeBytes} bytes.")]
    public static partial void NodeBlockSizeRejected(ILogger logger, Guid nodeId, int nodeMaxBlockSizeBytes, int clusterBlockSizeBytes);

    [LoggerMessage(EventId = 2026, Level = LogLevel.Information, Message = "Node monitor skipped a scan because a heartbeat changed a node concurrently.")]
    public static partial void NodeMonitorConflict(ILogger logger);

    [LoggerMessage(EventId = 2027, Level = LogLevel.Information, Message = "Stale-upload cleanup skipped a run because an upload changed concurrently.")]
    public static partial void CleanupConflict(ILogger logger);
}