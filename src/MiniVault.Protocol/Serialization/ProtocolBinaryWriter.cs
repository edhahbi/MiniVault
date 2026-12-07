using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace MiniVault.Protocol.Serialization;

/// <summary>Writes protocol payloads using big-endian integers and length-prefixed UTF-8 strings.</summary>
public sealed class ProtocolBinaryWriter
{
    private readonly ArrayBufferWriter<byte> buffer = new();

    public void WriteByte(byte value)
    {
        var span = buffer.GetSpan(1);
        span[0] = value;
        buffer.Advance(1);
    }

    public void WriteGuid(Guid value)
    {
        var span = buffer.GetSpan(16);
        value.TryWriteBytes(span);
        buffer.Advance(16);
    }

    public void WriteInt32(int value)
    {
        var span = buffer.GetSpan(sizeof(int));
        BinaryPrimitives.WriteInt32BigEndian(span, value);
        buffer.Advance(sizeof(int));
    }

    public void WriteUInt32(uint value)
    {
        var span = buffer.GetSpan(sizeof(uint));
        BinaryPrimitives.WriteUInt32BigEndian(span, value);
        buffer.Advance(sizeof(uint));
    }

    public void WriteInt64(long value)
    {
        var span = buffer.GetSpan(sizeof(long));
        BinaryPrimitives.WriteInt64BigEndian(span, value);
        buffer.Advance(sizeof(long));
    }

    public void WriteString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteInt32(bytes.Length);
        buffer.Write(bytes);
    }

    public void WriteBytes(ReadOnlySpan<byte> value) => buffer.Write(value);

    public byte[] ToArray() => buffer.WrittenSpan.ToArray();
}
