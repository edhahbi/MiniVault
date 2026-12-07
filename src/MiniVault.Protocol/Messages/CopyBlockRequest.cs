using MiniVault.Protocol.Serialization;

namespace MiniVault.Protocol.Messages;

/// <summary>Asks a source node to copy a local block to another node over TCP.</summary>
public sealed record CopyBlockRequest(
    Guid BlockId,
    string DestinationHost,
    int DestinationPort,
    string Checksum,
    string ClusterSecret)
{
    public static CopyBlockRequest Read(ReadOnlyMemory<byte> payload)
    {
        var reader = new ProtocolBinaryReader(payload);
        var blockId = reader.ReadGuid();
        var host = reader.ReadString(255);
        var port = reader.ReadInt32();
        var checksum = reader.ReadString(128);
        var secret = reader.ReadString(1024);
        reader.EnsureFullyConsumed();
        return new CopyBlockRequest(blockId, host, port, checksum, secret);
    }

    public byte[] ToPayload()
    {
        var writer = new ProtocolBinaryWriter();
        writer.WriteGuid(BlockId);
        writer.WriteString(DestinationHost);
        writer.WriteInt32(DestinationPort);
        writer.WriteString(Checksum);
        writer.WriteString(ClusterSecret);
        return writer.ToArray();
    }
}
