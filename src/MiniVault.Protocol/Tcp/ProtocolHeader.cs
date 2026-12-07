namespace MiniVault.Protocol.Tcp;

public readonly record struct ProtocolHeader(ProtocolCommand Command, Guid RequestId, uint PayloadLength);
