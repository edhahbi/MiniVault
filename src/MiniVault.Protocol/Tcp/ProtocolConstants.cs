namespace MiniVault.Protocol.Tcp;

/// <summary>Constants shared by the MiniVault binary transfer protocol.</summary>
public static class ProtocolConstants
{
    /// <summary>Protocol signature: ASCII "VLT1".</summary>
    public static ReadOnlySpan<byte> Magic => "VLT1"u8;

    public const byte Version = 1;

    /// <summary>Magic (4) + version (1) + command (1) + request id (16) + payload length (4).</summary>
    public const int HeaderSize = 26;

    public const int DefaultMaxPayloadBytes = 8 * 1024 * 1024;

    public static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan DefaultOperationTimeout = TimeSpan.FromSeconds(60);
}
