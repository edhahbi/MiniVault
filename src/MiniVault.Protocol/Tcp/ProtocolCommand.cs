namespace MiniVault.Protocol.Tcp;

public enum ProtocolCommand : byte
{
    PutBlock = 1,
    GetBlock = 2,
    DeleteBlock = 3,
    CopyBlock = 4,
    Ping = 5,
    Response = 6,
}
