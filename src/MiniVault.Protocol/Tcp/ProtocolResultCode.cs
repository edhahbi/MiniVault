namespace MiniVault.Protocol.Tcp;

public enum ProtocolResultCode : byte
{
    Ok = 0,
    NotFound = 1,
    AlreadyExists = 2,
    ChecksumMismatch = 3,
    InvalidRequest = 4,
    InsufficientSpace = 5,
    InternalError = 6,
    Unauthorized = 7,
}
