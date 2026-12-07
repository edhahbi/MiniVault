using MiniVault.Protocol.Serialization;
using MiniVault.Protocol.Tcp;

namespace MiniVault.Protocol.Messages;

/// <summary>Data carried inside a successful GET_BLOCK response.</summary>
public sealed record BlockData(long Size, string Checksum, byte[] Data)
{
    public static BlockData Read(ReadOnlyMemory<byte> payload)
    {
        var reader = new ProtocolBinaryReader(payload);
        var size = reader.ReadInt64();
        var checksum = reader.ReadString(128);

        if (size < 0 || size > int.MaxValue)
        {
            throw new ProtocolException("Block size is outside the allowed range.", ProtocolResultCode.InvalidRequest);
        }

        var data = reader.ReadBytes((int)size);
        reader.EnsureFullyConsumed();
        return new BlockData(size, checksum, data);
    }

    public byte[] ToPayload()
    {
        if (Size != Data.Length)
        {
            throw new InvalidOperationException("Block size must match the data length.");
        }

        var writer = new ProtocolBinaryWriter();
        writer.WriteInt64(Size);
        writer.WriteString(Checksum);
        writer.WriteBytes(Data);
        return writer.ToArray();
    }
}
