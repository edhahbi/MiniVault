using MiniVault.Protocol.Serialization;
using MiniVault.Protocol.Tcp;

namespace MiniVault.Protocol.Messages;

public sealed record ProtocolResponse(ProtocolResultCode ResultCode, string Message, byte[] Data)
{
    public bool IsSuccess => ResultCode == ProtocolResultCode.Ok;

    public static ProtocolResponse Ok(string message = "OK", byte[]? data = null) =>
        new(ProtocolResultCode.Ok, message, data ?? []);

    public static ProtocolResponse Error(ProtocolResultCode code, string message) =>
        new(code, message, []);

    public static ProtocolResponse Read(ReadOnlyMemory<byte> payload)
    {
        var reader = new ProtocolBinaryReader(payload);
        var code = (ProtocolResultCode)reader.ReadByte();
        var message = reader.ReadString(2048);
        var data = reader.ReadRemainingBytes();
        return new ProtocolResponse(code, message, data);
    }

    public byte[] ToPayload()
    {
        var writer = new ProtocolBinaryWriter();
        writer.WriteByte((byte)ResultCode);
        writer.WriteString(Message);
        writer.WriteBytes(Data);
        return writer.ToArray();
    }
}
