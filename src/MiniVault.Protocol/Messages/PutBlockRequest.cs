using MiniVault.Protocol.Serialization;
using MiniVault.Protocol.Tcp;

namespace MiniVault.Protocol.Messages;

/// <summary>Client or node writes a block. The node verifies the checksum before persisting.</summary>
public sealed record PutBlockRequest(Guid BlockId, long Size, string Checksum, byte[] Data)
{
    public static PutBlockRequest Read(ReadOnlyMemory<byte> payload)
    {
        var reader = new ProtocolBinaryReader(payload);
        var blockId = reader.ReadGuid();
        var size = reader.ReadInt64();
        var checksum = reader.ReadString(128);

        if (size < 0 || size > int.MaxValue)
        {
            throw new ProtocolException("Block size is outside the allowed range.", ProtocolResultCode.InvalidRequest);
        }

        var data = reader.ReadBytes((int)size);
        reader.EnsureFullyConsumed();

        return new PutBlockRequest(blockId, size, checksum, data);
    }

    public byte[] ToPayload()
    {
        if (Size != Data.Length)
        {
            throw new InvalidOperationException("Block size must match the data length.");
        }

        var writer = new ProtocolBinaryWriter();
        writer.WriteGuid(BlockId);
        writer.WriteInt64(Size);
        writer.WriteString(Checksum);
        writer.WriteBytes(Data);
        return writer.ToArray();
    }
}
