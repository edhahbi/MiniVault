using Microsoft.Extensions.Options;
using MiniVault.StorageNode.Configuration;

namespace MiniVault.StorageNode.Heartbeat;

/// <summary>Stable identity of this storage node, persisted under the data directory.</summary>
public sealed class NodeIdentity
{
    private const string NodeIdFileName = "node-id";

    public NodeIdentity(IOptions<StorageNodeOptions> options, ILogger<NodeIdentity> logger)
    {
        var configured = options.Value;
        var dataDirectory = Path.GetFullPath(configured.DataDirectory);
        Directory.CreateDirectory(dataDirectory);

        NodeId = ResolveNodeId(configured.NodeId, dataDirectory, logger);
        AdvertisedHost = configured.AdvertisedHost;
    }

    public Guid NodeId { get; }

    public string AdvertisedHost { get; }

    private static Guid ResolveNodeId(Guid configured, string dataDirectory, ILogger logger)
    {
        if (configured != Guid.Empty)
        {
            StorageNodeLog.NodeIdConfigured(logger, configured);
            return configured;
        }

        var path = Path.Combine(dataDirectory, NodeIdFileName);
        if (File.Exists(path))
        {
            var text = File.ReadAllText(path).Trim();
            if (Guid.TryParse(text, out var persisted))
            {
                StorageNodeLog.NodeIdLoaded(logger, persisted, path);
                return persisted;
            }

            StorageNodeLog.InvalidNodeIdFile(logger, path);
        }

        var generated = Guid.NewGuid();
        File.WriteAllText(path, generated.ToString("D"));
        StorageNodeLog.NodeIdGenerated(logger, generated, path);
        return generated;
    }
}
