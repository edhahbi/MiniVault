using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

using MiniVault.Protocol.Endpoints;
using MiniVault.Protocol.Tcp;
using MiniVault.Protocol.Transfer;

namespace MiniVault.UnitTests.Protocol;

/// <summary>Deadlines, cancellation and bounds on the client side of the TCP block protocol.</summary>
public sealed class BlockTransferClientTests : IDisposable
{
    private readonly TcpListener silentNode = new(IPAddress.Loopback, 0);
    private readonly List<TcpClient> acceptedConnections = [];

    public BlockTransferClientTests()
    {
        // Accepts connections and reads nothing, like a node that hangs mid-request.
        silentNode.Start();
        _ = AcceptForeverAsync();
    }

    private NodeEndpoint SilentEndpoint => new("127.0.0.1", ((IPEndPoint)silentNode.LocalEndpoint).Port);

    public void Dispose()
    {
        silentNode.Stop();
        foreach (var connection in acceptedConnections)
        {
            connection.Dispose();
        }
    }

    [Fact]
    public async Task PingAsync_NodeNeverResponds_FailsAtTheOperationDeadline()
    {
        var client = new BlockTransferClient(operationTimeout: TimeSpan.FromMilliseconds(300));
        var stopwatch = Stopwatch.StartNew();

        var exception = await Assert.ThrowsAsync<ProtocolException>(
            () => client.PingAsync(SilentEndpoint, TestContext.Current.CancellationToken));

        Assert.Contains("Timed out", exception.Message, StringComparison.Ordinal);
        Assert.InRange(stopwatch.Elapsed, TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task PingAsync_CallerCancels_ThrowsOperationCanceledInsteadOfATimeout()
    {
        var client = new BlockTransferClient(operationTimeout: TimeSpan.FromMinutes(5));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.PingAsync(SilentEndpoint, cancellation.Token));
    }

    [Fact]
    public async Task PingAsync_NothingListening_FailsWithProtocolException()
    {
        var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        var port = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();
        var client = new BlockTransferClient(connectTimeout: TimeSpan.FromSeconds(2));

        var exception = await Assert.ThrowsAsync<ProtocolException>(
            () => client.PingAsync(new NodeEndpoint("127.0.0.1", port), TestContext.Current.CancellationToken));

        Assert.Contains("connect", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PutBlockAsync_PayloadAboveClientLimit_IsRejectedBeforeConnecting()
    {
        var client = new BlockTransferClient(maxPayloadBytes: 1024);

        var exception = await Assert.ThrowsAsync<ProtocolException>(
            () => client.PutBlockAsync(SilentEndpoint, Guid.NewGuid(), new byte[2048], new string('0', 64), TestContext.Current.CancellationToken));

        Assert.Equal(ProtocolResultCode.InvalidRequest, exception.ResultCode);
        Assert.Empty(acceptedConnections);
    }

    private async Task AcceptForeverAsync()
    {
        try
        {
            while (true)
            {
                var connection = await silentNode.AcceptTcpClientAsync();
                lock (acceptedConnections)
                {
                    acceptedConnections.Add(connection);
                }
            }
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
        {
            // The listener was stopped.
        }
    }
}