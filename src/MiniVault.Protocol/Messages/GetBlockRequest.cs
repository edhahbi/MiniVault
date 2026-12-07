using MiniVault.Protocol.Serialization;

namespace MiniVault.Protocol.Messages;

public sealed record GetBlockRequest(Guid BlockId)
{
    public static GetBlockRequest Read(ReadOnlyMemory<byte> payload)
    {
        var reader = new ProtocolBinaryReader(payload);
        var blockId = reader.ReadGuid();
        reader.EnsureFullyConsumed();
        return new GetBlockRequest(blockId);
    }

    public byte[] ToPayload()
    {
        var writer = new ProtocolBinaryWriter();
        writer.WriteGuid(BlockId);
        return writer.ToArray();
    }
}
