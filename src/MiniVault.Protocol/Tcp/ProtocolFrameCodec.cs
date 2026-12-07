using System.Buffers.Binary;

namespace MiniVault.Protocol.Tcp;

/// <summary>Reads and writes framed MiniVault protocol messages.</summary>
public static class ProtocolFrameCodec
{
    public static async ValueTask<ProtocolFrame?> ReadFrameAsync(
        Stream stream,
        int maxPayloadBytes = ProtocolConstants.DefaultMaxPayloadBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPayloadBytes);

        var headerBuffer = new byte[ProtocolConstants.HeaderSize];
        var read = await stream.ReadAtLeastAsync(
            headerBuffer,
            ProtocolConstants.HeaderSize,
            throwOnEndOfStream: false,
            cancellationToken);

        if (read == 0)
        {
            return null;
        }

        if (read < ProtocolConstants.HeaderSize)
        {
            throw new ProtocolException("Connection closed in the middle of a frame header.", ProtocolResultCode.InvalidRequest);
        }

        if (!headerBuffer.AsSpan(0, 4).SequenceEqual(ProtocolConstants.Magic))
        {
            throw new ProtocolException("Invalid protocol magic.", ProtocolResultCode.InvalidRequest);
        }

        if (headerBuffer[4] != ProtocolConstants.Version)
        {
            throw new ProtocolException(
                $"Unsupported protocol version {headerBuffer[4]}.",
                ProtocolResultCode.InvalidRequest);
        }

        var command = (ProtocolCommand)headerBuffer[5];
        var requestId = new Guid(headerBuffer.AsSpan(6, 16));
        var payloadLength = BinaryPrimitives.ReadUInt32BigEndian(headerBuffer.AsSpan(22, 4));

        if (payloadLength > (uint)maxPayloadBytes)
        {
            throw new ProtocolException(
                $"Payload length {payloadLength} exceeds the maximum of {maxPayloadBytes} bytes.",
                ProtocolResultCode.InvalidRequest,
                requestId);
        }

        var payload = new byte[(int)payloadLength];
        if (payloadLength > 0)
        {
            try
            {
                await stream.ReadExactlyAsync(payload, cancellationToken);
            }
            catch (EndOfStreamException exception)
            {
                throw new ProtocolException(
                    "Connection closed in the middle of a frame payload.",
                    ProtocolResultCode.InvalidRequest,
                    requestId,
                    exception);
            }
        }

        return new ProtocolFrame(new ProtocolHeader(command, requestId, payloadLength), payload);
    }

    public static async ValueTask WriteFrameAsync(
        Stream stream,
        ProtocolCommand command,
        Guid requestId,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default)
    {
        var headerBuffer = new byte[ProtocolConstants.HeaderSize];
        ProtocolConstants.Magic.CopyTo(headerBuffer);
        headerBuffer[4] = ProtocolConstants.Version;
        headerBuffer[5] = (byte)command;
        requestId.TryWriteBytes(headerBuffer.AsSpan(6, 16));
        BinaryPrimitives.WriteUInt32BigEndian(headerBuffer.AsSpan(22, 4), (uint)payload.Length);

        await stream.WriteAsync(headerBuffer, cancellationToken);
        if (!payload.IsEmpty)
        {
            await stream.WriteAsync(payload, cancellationToken);
        }

        await stream.FlushAsync(cancellationToken);
    }
}
