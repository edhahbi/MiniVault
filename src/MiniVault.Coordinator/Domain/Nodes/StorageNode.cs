using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Domain.Nodes;

public sealed class StorageNode
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Host { get; set; } = string.Empty;

    public int TcpPort { get; set; }

    public NodeStatus Status { get; set; } = NodeStatus.Healthy;

    public DateTimeOffset LastHeartbeatAt { get; set; }

    public long CapacityBytes { get; set; }

    public long UsedBytes { get; set; }

    public int BlockCount { get; set; }

    public DateTimeOffset RegisteredAt { get; set; }

    public ICollection<Files.BlockReplica> Replicas { get; set; } = [];

    public long AvailableBytes => Math.Max(0, CapacityBytes - UsedBytes);

    public double Utilization => CapacityBytes <= 0 ? 1 : (double)UsedBytes / CapacityBytes;

    public void ApplyHeartbeat(
        string host,
        int tcpPort,
        long capacityBytes,
        long usedBytes,
        int blockCount,
        DateTimeOffset now)
    {
        Host = host;
        TcpPort = tcpPort;
        CapacityBytes = capacityBytes;
        UsedBytes = usedBytes;
        BlockCount = blockCount;
        LastHeartbeatAt = now;

        if (Status != NodeStatus.Draining)
        {
            Status = NodeStatus.Healthy;
        }
    }
}
