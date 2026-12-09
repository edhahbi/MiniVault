using MiniVault.Coordinator.Domain;
using MiniVault.Coordinator.Domain.Files;
using MiniVault.Coordinator.Domain.Nodes;
using MiniVault.Protocol.Contracts;

using CoordinatorNode = MiniVault.Coordinator.Domain.Nodes.StorageNode;

namespace MiniVault.UnitTests.Coordinator;

/// <summary>The state machines in DATA_MODEL.md §3–§7: every allowed path, and the rejections.</summary>
public sealed class StateTransitionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    // File (§3)

    [Fact]
    public void File_UploadingToAvailableToDeleting_IsAllowed()
    {
        var file = new FileEntry();

        file.MarkAvailable(new string('a', 64), Now);
        file.MarkDeleting(Now);

        Assert.Equal(FileStatus.Deleting, file.Status);
    }

    [Fact]
    public void File_UploadingToDeleting_IsAllowedAndRepeatable()
    {
        var file = new FileEntry();

        file.MarkDeleting(Now);
        file.MarkDeleting(Now);

        Assert.Equal(FileStatus.Deleting, file.Status);
    }

    [Fact]
    public void File_MarkAvailableTwice_IsRejected()
    {
        var file = new FileEntry();
        file.MarkAvailable(new string('a', 64), Now);

        var exception = Assert.Throws<InvalidStateTransitionException>(() => file.MarkAvailable(new string('b', 64), Now));

        Assert.Equal(FileStatus.Available, exception.From);
        Assert.Equal(new string('a', 64), file.ContentHash);
    }

    [Fact]
    public void File_DeletingToAvailable_IsRejected()
    {
        var file = new FileEntry();
        file.MarkDeleting(Now);

        Assert.Throws<InvalidStateTransitionException>(() => file.MarkAvailable(new string('a', 64), Now));
        Assert.Equal(FileStatus.Deleting, file.Status);
    }

    // Upload (§4)

    [Fact]
    public void Upload_CompleteTwice_IsRejected()
    {
        var upload = new UploadOperation();
        upload.MarkCompleted(Now);

        Assert.Throws<InvalidStateTransitionException>(() => upload.MarkCompleted(Now.AddMinutes(1)));
        Assert.Equal(Now, upload.CompletedAt);
    }

    // Replica (§5)

    [Fact]
    public void Replica_FullLifecycle_IsAllowed()
    {
        var replica = new BlockReplica();

        replica.MarkHealthy(Now);
        replica.MarkSuspected();
        replica.MarkHealthy(Now);
        replica.MarkSuspected();
        replica.MarkMissing();
        replica.MarkHealthy(Now);
        replica.MarkMissing();

        Assert.Equal(ReplicaState.Missing, replica.State);
    }

    [Fact]
    public void Replica_CopyingToSuspected_IsRejected()
    {
        var replica = new BlockReplica();

        Assert.Throws<InvalidStateTransitionException>(replica.MarkSuspected);
        Assert.Equal(ReplicaState.Copying, replica.State);
    }

    [Fact]
    public void Replica_CopyingToMissing_IsRejected()
    {
        var replica = new BlockReplica();

        Assert.Throws<InvalidStateTransitionException>(replica.MarkMissing);
        Assert.Equal(ReplicaState.Copying, replica.State);
    }

    [Fact]
    public void Replica_MissingToSuspected_IsRejected()
    {
        // Otherwise a missing replica could become Suspected and then Healthy on the next
        // heartbeat, although the node does not hold the block.
        var replica = new BlockReplica();
        replica.MarkHealthy(Now);
        replica.MarkMissing();

        Assert.Throws<InvalidStateTransitionException>(replica.MarkSuspected);
        Assert.Equal(ReplicaState.Missing, replica.State);
    }

    // Node (§6)

    [Fact]
    public void Node_HealthySuspectOfflineAndBack_IsAllowed()
    {
        var node = new CoordinatorNode();

        node.MarkSuspect();
        node.MarkOffline();
        node.ApplyHeartbeat("127.0.0.1", 7001, 100, 0, 0, Now);

        Assert.Equal(NodeStatus.Healthy, node.Status);
        Assert.Equal(Now, node.LastHeartbeatAt);
    }

    [Fact]
    public void Node_HealthyToOffline_IsRejected()
    {
        var node = new CoordinatorNode();

        Assert.Throws<InvalidStateTransitionException>(node.MarkOffline);
        Assert.Equal(NodeStatus.Healthy, node.Status);
    }

    [Fact]
    public void Node_OfflineToSuspect_IsRejected()
    {
        var node = new CoordinatorNode();
        node.MarkSuspect();
        node.MarkOffline();

        Assert.Throws<InvalidStateTransitionException>(node.MarkSuspect);
        Assert.Equal(NodeStatus.Offline, node.Status);
    }

    // Repair (§7)

    [Fact]
    public void Repair_PendingToCopyingToCompleted_IsAllowed()
    {
        var operation = new RepairOperation();

        operation.StartCopying();
        operation.MarkCompleted(Now);

        Assert.Equal(RepairStatus.Completed, operation.Status);
    }

    [Fact]
    public void Repair_PendingToCompleted_IsRejected()
    {
        var operation = new RepairOperation();

        Assert.Throws<InvalidStateTransitionException>(() => operation.MarkCompleted(Now));
    }

    [Fact]
    public void Repair_CompletedToFailed_IsRejected()
    {
        var operation = new RepairOperation();
        operation.StartCopying();
        operation.MarkCompleted(Now);

        Assert.Throws<InvalidStateTransitionException>(() => operation.MarkFailed("late failure", Now));
        Assert.Equal(RepairStatus.Completed, operation.Status);
    }

    [Fact]
    public void Repair_MarkFailed_TruncatesTheStoredError()
    {
        var operation = new RepairOperation();
        operation.StartCopying();

        operation.MarkFailed(new string('x', 2000), Now);

        Assert.Equal(1024, operation.Error!.Length);
    }
}