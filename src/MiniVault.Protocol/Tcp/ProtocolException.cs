namespace MiniVault.Protocol.Tcp;

public sealed class ProtocolException : Exception
{
    public ProtocolException(string message, ProtocolResultCode? resultCode = null, Guid? requestId = null, Exception? inner = null)
        : base(message, inner)
    {
        ResultCode = resultCode;
        RequestId = requestId;
    }

    public ProtocolResultCode? ResultCode { get; }

    public Guid? RequestId { get; }
}
