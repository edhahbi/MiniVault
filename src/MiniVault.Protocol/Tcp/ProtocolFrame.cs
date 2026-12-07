namespace MiniVault.Protocol.Tcp;

public sealed record ProtocolFrame(ProtocolHeader Header, byte[] Payload);
