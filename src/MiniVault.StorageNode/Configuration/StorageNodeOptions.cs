namespace MiniVault.StorageNode.Configuration;

public sealed class StorageNodeOptions
{
    public const string SectionName = "Node";

    public Guid NodeId { get; set; }

    public string AdvertisedHost { get; set; } = "localhost";

    /// <summary>TCP transfer port. Use 0 to bind an ephemeral port (tests).</summary>
    public int TcpPort { get; set; } = 7001;

    public string DataDirectory { get; set; } = "./data";

    public string CoordinatorUrl { get; set; } = "http://localhost:5000";

    public string ClusterSecret { get; set; } = string.Empty;

    /// <summary>Logical capacity reported to the Coordinator. Zero means use the data drive's free space.</summary>
    public long CapacityBytes { get; set; } = 10L * 1024 * 1024 * 1024;

    public int MaxBlockSizeBytes { get; set; } = 4 * 1024 * 1024;

    public int MaxPayloadBytes { get; set; } = 8 * 1024 * 1024;

    public int MaxConnections { get; set; } = 64;

    public int HeartbeatIntervalSeconds { get; set; } = 2;

    public int ConnectionIdleTimeoutSeconds { get; set; } = 300;
}
