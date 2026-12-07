using Microsoft.Extensions.Options;
using MiniVault.Coordinator.Configuration;
using MiniVault.Coordinator.Domain.Nodes;
using MiniVault.Protocol.Endpoints;
using MiniVault.Protocol.Messages;
using MiniVault.Protocol.Tcp;
using MiniVault.Protocol.Transfer;

namespace MiniVault.Coordinator.Infrastructure.StorageNodeClients;

/// <summary>Wraps the TCP block protocol with timeouts and Coordinator logging.</summary>
public sealed class NodeTransfer
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(15);

    private readonly BlockTransferClient client;
    private readonly ILogger<NodeTransfer> logger;

    public NodeTransfer(IOptions<ClusterOptions> options, ILogger<NodeTransfer> logger)
    {
        this.logger = logger;
        client = new BlockTransferClient(
            options.Value.BlockSizeBytes + (1024 * 1024),
            connectTimeout: TimeSpan.FromSeconds(5),
            operationTimeout: TimeSpan.FromSeconds(30));
    }

    public Task<ProtocolResponse> PingAsync(StorageNode node, CancellationToken cancellationToken) =>
        ExecuteAsync(
            node.Host,
            node.TcpPort,
            token => client.PingAsync(Endpoint(node), token),
            cancellationToken);

    public Task<ProtocolResponse> DeleteBlockAsync(
        StorageNode node,
        Guid blockId,
        string clusterSecret,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            node.Host,
            node.TcpPort,
            token => client.DeleteBlockAsync(Endpoint(node), blockId, clusterSecret, token),
            cancellationToken);

    public Task<ProtocolResponse> CopyBlockAsync(
        StorageNode source,
        StorageNode destination,
        Guid blockId,
        string checksum,
        string clusterSecret,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            source.Host,
            source.TcpPort,
            token => client.CopyBlockAsync(
                Endpoint(source),
                blockId,
                Endpoint(destination),
                checksum,
                clusterSecret,
                token),
            cancellationToken);

    public Task<BlockTransferResult> GetBlockAsync(
        StorageNode node,
        Guid blockId,
        CancellationToken cancellationToken) =>
        GetBlockAsync(node.Host, node.TcpPort, blockId, cancellationToken);

    public Task<ProtocolResponse> PutBlockAsync(
        string host,
        int port,
        Guid blockId,
        byte[] data,
        string checksum,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            host,
            port,
            token => client.PutBlockAsync(
                new NodeEndpoint(host, port),
                blockId,
                data,
                checksum,
                token),
            cancellationToken);

    public Task<BlockTransferResult> GetBlockAsync(
        string host,
        int port,
        Guid blockId,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            host,
            port,
            token => client.GetBlockAsync(new NodeEndpoint(host, port), blockId, token),
            cancellationToken);

    private async Task<ProtocolResponse> ExecuteAsync(
        string host,
        int port,
        Func<CancellationToken, Task<ProtocolResponse>> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(CallTimeout);
            return await operation(timeout.Token);
        }
        catch (ProtocolException exception)
        {
            CoordinatorLog.NodeRequestFailed(logger, host, port, exception.Message);
            return ProtocolResponse.Error(ProtocolResultCode.InternalError, exception.Message);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            CoordinatorLog.NodeRequestFailed(logger, host, port, "The request timed out.");
            return ProtocolResponse.Error(ProtocolResultCode.InternalError, "The node request timed out.");
        }
    }

    private async Task<BlockTransferResult> ExecuteAsync(
        string host,
        int port,
        Func<CancellationToken, Task<BlockTransferResult>> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(CallTimeout);
            return await operation(timeout.Token);
        }
        catch (ProtocolException exception)
        {
            CoordinatorLog.NodeRequestFailed(logger, host, port, exception.Message);
            return new BlockTransferResult(
                ProtocolResponse.Error(ProtocolResultCode.InternalError, exception.Message),
                null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            CoordinatorLog.NodeRequestFailed(logger, host, port, "The node request timed out.");
            return new BlockTransferResult(
                ProtocolResponse.Error(ProtocolResultCode.InternalError, "The node request timed out."),
                null);
        }
    }

    private static NodeEndpoint Endpoint(StorageNode node) => new(node.Host, node.TcpPort);
}
