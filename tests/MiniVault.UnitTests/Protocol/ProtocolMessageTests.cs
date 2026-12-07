using MiniVault.Protocol.Messages;
using MiniVault.Protocol.Tcp;

namespace MiniVault.UnitTests.Protocol;

public sealed class ProtocolMessageTests
{
    [Fact]
    public void PutBlockRequest_RoundTrips()
    {
        var request = new PutBlockRequest(Guid.NewGuid(), 4, "abcd", new byte[] { 1, 2, 3, 4 });

        var parsed = PutBlockRequest.Read(request.ToPayload());

        Assert.Equal(request.BlockId, parsed.BlockId);
        Assert.Equal(request.Size, parsed.Size);
        Assert.Equal(request.Checksum, parsed.Checksum);
        Assert.Equal<byte>(request.Data, parsed.Data);
    }

    [Fact]
    public void PutBlockRequest_SizeMismatch_Throws()
    {
        var request = new PutBlockRequest(Guid.NewGuid(), 5, "abcd", new byte[] { 1, 2, 3, 4 });

        Assert.Throws<InvalidOperationException>(() => request.ToPayload());
    }

    [Fact]
    public void PutBlockRequest_TrailingBytes_Throws()
    {
        var payload = new PutBlockRequest(Guid.NewGuid(), 2, "abcd", new byte[] { 1, 2 }).ToPayload();
        var withTrailing = payload.Concat(new byte[] { 0 }).ToArray();

        var exception = Assert.Throws<ProtocolException>(() => PutBlockRequest.Read(withTrailing));

        Assert.Equal(ProtocolResultCode.InvalidRequest, exception.ResultCode);
    }

    [Fact]
    public void GetBlockRequest_RoundTrips()
    {
        var request = new GetBlockRequest(Guid.NewGuid());

        var parsed = GetBlockRequest.Read(request.ToPayload());

        Assert.Equal(request.BlockId, parsed.BlockId);
    }

    [Fact]
    public void DeleteBlockRequest_RoundTrips()
    {
        var request = new DeleteBlockRequest(Guid.NewGuid(), "secret");

        var parsed = DeleteBlockRequest.Read(request.ToPayload());

        Assert.Equal(request.BlockId, parsed.BlockId);
        Assert.Equal(request.ClusterSecret, parsed.ClusterSecret);
    }

    [Fact]
    public void CopyBlockRequest_RoundTrips()
    {
        var request = new CopyBlockRequest(Guid.NewGuid(), "node-2", 7002, "checksum", "secret");

        var parsed = CopyBlockRequest.Read(request.ToPayload());

        Assert.Equal(request, parsed);
    }

    [Fact]
    public void ProtocolResponse_RoundTripsData()
    {
        var response = new ProtocolResponse(ProtocolResultCode.Ok, "done", new byte[] { 5, 6, 7 });

        var parsed = ProtocolResponse.Read(response.ToPayload());

        Assert.Equal(response.ResultCode, parsed.ResultCode);
        Assert.Equal(response.Message, parsed.Message);
        Assert.Equal<byte>(response.Data, parsed.Data);
    }

    [Fact]
    public void BlockData_RoundTrips()
    {
        var data = new BlockData(3, "abcdef", new byte[] { 1, 2, 3 });

        var parsed = BlockData.Read(data.ToPayload());

        Assert.Equal(data.Size, parsed.Size);
        Assert.Equal(data.Checksum, parsed.Checksum);
        Assert.Equal<byte>(data.Data, parsed.Data);
    }

    [Fact]
    public void BlockData_NegativeSize_Throws()
    {
        var payload = new BlockData(0, "abcdef", []).ToPayload();
        // Overwrite the size field (first 8 bytes) with -1.
        BitConverter.GetBytes(-1L).Reverse().ToArray().CopyTo(payload, 0);

        var exception = Assert.Throws<ProtocolException>(() => BlockData.Read(payload));

        Assert.Equal(ProtocolResultCode.InvalidRequest, exception.ResultCode);
    }
}
