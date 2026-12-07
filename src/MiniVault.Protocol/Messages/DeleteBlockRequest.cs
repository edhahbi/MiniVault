using MiniVault.Protocol.Serialization;

namespace MiniVault.Protocol.Messages;

/// <summary>Coordinator deletes a block. The cluster secret prevents arbitrary client deletions.</summary>
public sealed record DeleteBlockRequest(Guid BlockId, string ClusterSecret)
{
    public static DeleteBlockRequest Read(ReadOnlyMemory<byte> payload)
    {
        var reader = new ProtocolBinaryReader(payload);
        var blockId = reader.ReadGuid();
        var secret = reader.ReadString(1024);
        reader.EnsureFullyConsumed();
        return new DeleteBlockRequest(blockId, secret);
    }

    public byte[] ToPayload()
    {
        var writer = new ProtocolBinaryWriter();
        writer.WriteGuid(BlockId);
        writer.WriteString(ClusterSecret);
        return writer.ToArray();
    }
}
