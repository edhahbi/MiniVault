using System.Buffers.Binary;
using MiniVault.Protocol.Tcp;

namespace MiniVault.UnitTests.Protocol;

public sealed class ProtocolFrameCodecTests
{
    [Fact]
    public async Task WriteThenRead_RoundTripsFrame()
    {
        var requestId = Guid.NewGuid();
        var payload = new byte[] { 1, 2, 3, 4, 5 };
        await using var stream = new MemoryStream();

        await ProtocolFrameCodec.WriteFrameAsync(stream, ProtocolCommand.PutBlock, requestId, payload);
        stream.Position = 0;
        var frame = await ProtocolFrameCodec.ReadFrameAsync(stream);

        Assert.NotNull(frame);
        Assert.Equal(ProtocolCommand.PutBlock, frame.Header.Command);
        Assert.Equal(requestId, frame.Header.RequestId);
        Assert.Equal<byte>(payload, frame.Payload);
    }

    [Fact]
    public async Task ReadFrame_HandlesSingleByteReads()
    {
        var requestId = Guid.NewGuid();
        var payload = new byte[100];
        Random.Shared.NextBytes(payload);

        await using var inner = new MemoryStream();
        await ProtocolFrameCodec.WriteFrameAsync(inner, ProtocolCommand.GetBlock, requestId, payload);
        inner.Position = 0;

        await using var trickle = new OneByteReadStream(inner);
        var frame = await ProtocolFrameCodec.ReadFrameAsync(trickle);

        Assert.NotNull(frame);
        Assert.Equal(requestId, frame.Header.RequestId);
        Assert.Equal<byte>(payload, frame.Payload);
    }

    [Fact]
    public async Task ReadFrame_MultipleMessagesOnOneStream_ReadsEachMessage()
    {
        await using var stream = new MemoryStream();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();

        await ProtocolFrameCodec.WriteFrameAsync(stream, ProtocolCommand.Ping, firstId, ReadOnlyMemory<byte>.Empty);
        await ProtocolFrameCodec.WriteFrameAsync(stream, ProtocolCommand.GetBlock, secondId, new byte[] { 9, 8, 7 });
        stream.Position = 0;

        var first = await ProtocolFrameCodec.ReadFrameAsync(stream);
        var second = await ProtocolFrameCodec.ReadFrameAsync(stream);
        var end = await ProtocolFrameCodec.ReadFrameAsync(stream);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Null(end);
        Assert.Equal(firstId, first.Header.RequestId);
        Assert.Equal(secondId, second.Header.RequestId);
        Assert.Equal<byte>(new byte[] { 9, 8, 7 }, second.Payload);
    }

    [Fact]
    public async Task ReadFrame_CleanEof_ReturnsNull()
    {
        await using var stream = new MemoryStream();

        var frame = await ProtocolFrameCodec.ReadFrameAsync(stream);

        Assert.Null(frame);
    }

    [Fact]
    public async Task ReadFrame_TruncatedHeader_Throws()
    {
        await using var stream = new MemoryStream("VLT1"u8.ToArray());

        var exception = await Assert.ThrowsAsync<ProtocolException>(
            async () => await ProtocolFrameCodec.ReadFrameAsync(stream));

        Assert.Contains("header", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReadFrame_TruncatedPayload_Throws()
    {
        var requestId = Guid.NewGuid();
        await using var stream = new MemoryStream();
        var header = BuildHeader(ProtocolCommand.PutBlock, requestId, payloadLength: 10);
        await stream.WriteAsync(header);
        await stream.WriteAsync(new byte[] { 1, 2, 3 });
        stream.Position = 0;

        var exception = await Assert.ThrowsAsync<ProtocolException>(
            async () => await ProtocolFrameCodec.ReadFrameAsync(stream));

        Assert.Equal(requestId, exception.RequestId);
        Assert.Contains("payload", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReadFrame_PayloadTooLarge_ThrowsBeforeAllocating()
    {
        var requestId = Guid.NewGuid();
        await using var stream = new MemoryStream();
        await stream.WriteAsync(BuildHeader(ProtocolCommand.PutBlock, requestId, payloadLength: 1024));
        stream.Position = 0;

        var exception = await Assert.ThrowsAsync<ProtocolException>(
            async () => await ProtocolFrameCodec.ReadFrameAsync(stream, maxPayloadBytes: 128));

        Assert.Equal(requestId, exception.RequestId);
        Assert.Equal(ProtocolResultCode.InvalidRequest, exception.ResultCode);
    }

    [Fact]
    public async Task ReadFrame_InvalidMagic_Throws()
    {
        await using var stream = new MemoryStream();
        var header = BuildHeader(ProtocolCommand.Ping, Guid.NewGuid(), 0);
        "BAD!"u8.CopyTo(header);
        await stream.WriteAsync(header);
        stream.Position = 0;

        await Assert.ThrowsAsync<ProtocolException>(
            async () => await ProtocolFrameCodec.ReadFrameAsync(stream));
    }

    [Fact]
    public async Task ReadFrame_UnsupportedVersion_Throws()
    {
        await using var stream = new MemoryStream();
        var header = BuildHeader(ProtocolCommand.Ping, Guid.NewGuid(), 0);
        header[4] = 99;
        await stream.WriteAsync(header);
        stream.Position = 0;

        var exception = await Assert.ThrowsAsync<ProtocolException>(
            async () => await ProtocolFrameCodec.ReadFrameAsync(stream));

        Assert.Contains("version", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] BuildHeader(ProtocolCommand command, Guid requestId, uint payloadLength)
    {
        var header = new byte[ProtocolConstants.HeaderSize];
        ProtocolConstants.Magic.CopyTo(header);
        header[4] = ProtocolConstants.Version;
        header[5] = (byte)command;
        requestId.TryWriteBytes(header.AsSpan(6, 16));
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(22, 4), payloadLength);
        return header;
    }

    private sealed class OneByteReadStream(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            inner.Read(buffer, offset, Math.Min(count, 1));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer[..Math.Min(buffer.Length, 1)], cancellationToken);

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
