using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using MiniVault.Coordinator.Infrastructure.StorageNodeClients;
using MiniVault.Protocol.Contracts;
using MiniVault.Protocol.Tcp;
using MiniVault.TestSupport;

using CoordinatorNode = MiniVault.Coordinator.Domain.Nodes.StorageNode;

namespace MiniVault.IntegrationTests;

/// <summary>Milestone 03: registration, node health, shutdown and connection deadlines.</summary>
public sealed class NodeNetworkingTests(MiniVaultClusterFixture fixture)
    : IClassFixture<MiniVaultClusterFixture>
{
    [Fact]
    public async Task ThreeNodes_RegisterAndReportHealthAndCapacity()
    {
        using var admin = new VaultApiClient(fixture.CoordinatorUrl, await fixture.GetAdminTokenAsync());

        var nodes = await admin.GetNodesAsync(TestContext.Current.CancellationToken);

        var registered = nodes.Where(node => fixture.Nodes.Any(handle => handle.NodeId == node.Id)).ToArray();
        Assert.Equal(3, registered.Length);
        Assert.All(registered, node =>
        {
            Assert.Equal(NodeStatus.Healthy, node.Status);
            Assert.Equal(64L * 1024 * 1024, node.CapacityBytes);
            Assert.Equal(fixture.Nodes.Single(handle => handle.NodeId == node.Id).TcpPort, node.TcpPort);
        });
    }

    [Fact]
    public async Task Coordinator_PingsEveryRegisteredNodeOverTcp()
    {
        var transfer = fixture.Coordinator.Services.GetRequiredService<NodeTransfer>();

        foreach (var handle in fixture.Nodes)
        {
            var node = new CoordinatorNode { Id = handle.NodeId, Host = "127.0.0.1", TcpPort = handle.TcpPort };

            var response = await transfer.PingAsync(node, TestContext.Current.CancellationToken);

            Assert.True(response.IsSuccess, response.Message);
        }
    }

    [Fact]
    public async Task Register_NodeBlockLimitBelowClusterBlockSize_IsRejectedWithStableCode()
    {
        using var client = CreateNodeClient(MiniVaultClusterFixture.SharedSecret);
        var nodeId = Guid.NewGuid();
        var request = new NodeRegistrationRequest(
            nodeId,
            "127.0.0.1",
            7001,
            1024 * 1024,
            0,
            [],
            MiniVaultClusterFixture.BlockSizeBytes - 1);

        using var response = await client.PostAsJsonAsync("/api/cluster/nodes/register", request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("nodes.block-size-unsupported", await ReadProblemCodeAsync(response));
        Assert.DoesNotContain(await GetNodeIdsAsync(), id => id == nodeId);
    }

    [Fact]
    public async Task Register_WithoutClusterSecret_IsUnauthorized()
    {
        using var client = CreateNodeClient(clusterSecret: null);
        var request = new NodeRegistrationRequest(
            Guid.NewGuid(),
            "127.0.0.1",
            7001,
            1024 * 1024,
            0,
            [],
            MiniVaultClusterFixture.BlockSizeBytes);

        using var response = await client.PostAsJsonAsync("/api/cluster/nodes/register", request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task StartNode_WithBlockLimitBelowClusterBlockSize_NeverJoinsTheCluster()
    {
        var nodeId = Guid.NewGuid();
        var handle = await fixture.StartNodeAsync(
            nodeId,
            Path.Combine(fixture.RootDirectory, $"small-{nodeId:N}"),
            new Dictionary<string, string?>
            {
                ["Node:MaxBlockSizeBytes"] = (MiniVaultClusterFixture.BlockSizeBytes / 2).ToString(CultureInfo.InvariantCulture),
            });

        try
        {
            // The node retries registration every second; give it several attempts.
            await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

            Assert.DoesNotContain(await GetNodeIdsAsync(), id => id == nodeId);
        }
        finally
        {
            await fixture.StopNodeAsync(handle);
        }
    }

    [Fact]
    public async Task StopNode_WithPartialRequestInFlight_ShutsDownPromptlyAndStoresNothing()
    {
        var node = fixture.Nodes[0];
        var (nodeId, dataDirectory) = (node.NodeId, node.DataDirectory);
        var blockId = Guid.NewGuid();
        using var connection = new TcpClient();
        await connection.ConnectAsync(IPAddress.Loopback, node.TcpPort, TestContext.Current.CancellationToken);
        var stream = connection.GetStream();
        await stream.WriteAsync(CreatePartialPutBlockFrame(blockId), TestContext.Current.CancellationToken);

        var stopwatch = Stopwatch.StartNew();
        await fixture.StopNodeAsync(node);
        stopwatch.Stop();
        var closedByNode = await ReadsEndOfStreamAsync(stream, TimeSpan.FromSeconds(5));
        var restarted = await fixture.StartNodeAsync(nodeId, dataDirectory);
        await fixture.WaitForHealthyNodesAsync(3, TimeSpan.FromSeconds(20));

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"Shutdown took {stopwatch.Elapsed}.");
        Assert.True(closedByNode);
        Assert.False(restarted.Store.Contains(blockId));
        Assert.Empty(Directory.EnumerateFiles(restarted.Store.TempDirectory));
    }

    [Fact]
    public async Task IdleConnection_IsClosedByTheNodeAfterItsIdleTimeout()
    {
        var nodeId = Guid.NewGuid();
        var handle = await fixture.StartNodeAsync(
            nodeId,
            Path.Combine(fixture.RootDirectory, $"idle-{nodeId:N}"),
            new Dictionary<string, string?>
            {
                ["Node:ConnectionIdleTimeoutSeconds"] = "1",
                // Keep this node out of the cluster so it never receives replicas.
                ["Node:ClusterSecret"] = "not-the-cluster-secret",
            });

        try
        {
            using var connection = new TcpClient();
            await connection.ConnectAsync(IPAddress.Loopback, handle.TcpPort, TestContext.Current.CancellationToken);

            var closed = await ReadsEndOfStreamAsync(connection.GetStream(), TimeSpan.FromSeconds(5));

            Assert.True(closed);
        }
        finally
        {
            await fixture.StopNodeAsync(handle);
        }
    }

    private HttpClient CreateNodeClient(string? clusterSecret)
    {
        var client = new HttpClient { BaseAddress = new Uri(fixture.CoordinatorUrl) };
        if (clusterSecret is not null)
        {
            client.DefaultRequestHeaders.Add("X-Cluster-Secret", clusterSecret);
        }

        return client;
    }

    private async Task<Guid[]> GetNodeIdsAsync()
    {
        using var admin = new VaultApiClient(fixture.CoordinatorUrl, await fixture.GetAdminTokenAsync());
        var nodes = await admin.GetNodesAsync(TestContext.Current.CancellationToken);
        return nodes.Select(node => node.Id).ToArray();
    }

    private static async Task<string?> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return body.RootElement.GetProperty("code").GetString();
    }

    /// <summary>A PutBlock header announcing 4 KiB of payload, followed by only 100 bytes of it.</summary>
    private static byte[] CreatePartialPutBlockFrame(Guid blockId)
    {
        var frame = new byte[ProtocolConstants.HeaderSize + 100];
        ProtocolConstants.Magic.CopyTo(frame);
        frame[4] = ProtocolConstants.Version;
        frame[5] = (byte)ProtocolCommand.PutBlock;
        blockId.TryWriteBytes(frame.AsSpan(6, 16));
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(22, 4), 4096);
        return frame;
    }

    private static async Task<bool> ReadsEndOfStreamAsync(NetworkStream stream, TimeSpan timeout)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(timeout);
        var buffer = new byte[256];
        try
        {
            while (true)
            {
                if (await stream.ReadAsync(buffer, deadline.Token) == 0)
                {
                    return true;
                }
            }
        }
        catch (IOException)
        {
            return true;
        }
        catch (OperationCanceledException) when (!TestContext.Current.CancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}