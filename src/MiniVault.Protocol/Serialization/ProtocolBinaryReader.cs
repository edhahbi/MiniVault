using System.Buffers.Binary;
using System.Text;

using MiniVault.Protocol.Tcp;

namespace MiniVault.Protocol.Serialization;

/// <summary>Reads protocol payloads using big-endian integers and length-prefixed UTF-8 strings.</summary>
public sealed class ProtocolBinaryReader(ReadOnlyMemory<byte> payload)
{
    private int position;

    public int Remaining => payload.Length - position;

    public byte ReadByte()
    {
        EnsureAvailable(sizeof(byte));
        return payload.Span[position++];
    }

    public Guid ReadGuid()
    {
        EnsureAvailable(16);
        var value = new Guid(payload.Span.Slice(position, 16));
        position += 16;
        return value;
    }

    public int ReadInt32()
    {
        EnsureAvailable(sizeof(int));
        var value = BinaryPrimitives.ReadInt32BigEndian(payload.Span.Slice(position, sizeof(int)));
        position += sizeof(int);
        return value;
    }

    public uint ReadUInt32()
    {
        EnsureAvailable(sizeof(uint));
        var value = BinaryPrimitives.ReadUInt32BigEndian(payload.Span.Slice(position, sizeof(uint)));
        position += sizeof(uint);
        return value;
    }

    public long ReadInt64()
    {
        EnsureAvailable(sizeof(long));
        var value = BinaryPrimitives.ReadInt64BigEndian(payload.Span.Slice(position, sizeof(long)));
        position += sizeof(long);
        return value;
    }

    public string ReadString(int maxBytes = 4096)
    {
        var length = ReadInt32();
        if (length < 0 || length > maxBytes)
        {
            throw Invalid($"String length {length} is outside the allowed range.");
        }

        EnsureAvailable(length);
        var value = Encoding.UTF8.GetString(payload.Span.Slice(position, length));
        position += length;
        return value;
    }

    public byte[] ReadBytes(int count)
    {
        if (count < 0)
        {
            throw Invalid("Byte count cannot be negative.");
        }

        EnsureAvailable(count);
        var value = payload.Span.Slice(position, count).ToArray();
        position += count;
        return value;
    }

    public byte[] ReadRemainingBytes()
    {
        var value = payload.Span[position..].ToArray();
        position = payload.Length;
        return value;
    }

    public void EnsureFullyConsumed()
    {
        if (Remaining != 0)
        {
            throw Invalid($"{Remaining} unexpected trailing bytes in payload.");
        }
    }

    private void EnsureAvailable(int count)
    {
        if (count > Remaining)
        {
            throw Invalid("Payload is truncated.");
        }
    }

    private static ProtocolException Invalid(string message) =>
        new(message, ProtocolResultCode.InvalidRequest);
}