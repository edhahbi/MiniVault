namespace MiniVault.Protocol.Contracts;

public enum FileStatus
{
    Uploading,
    Available,
    Deleting,
    Failed,
}

public enum NodeStatus
{
    Healthy,
    Suspect,
    Offline,
    Draining,
}

public enum ReplicaState
{
    Healthy,
    Suspected,
    Missing,
    Copying,
}

public enum UploadStatus
{
    Pending,
    Committing,
    Completed,
    Failed,
}

public enum RepairStatus
{
    Pending,
    Copying,
    Completed,
    Failed,
}
