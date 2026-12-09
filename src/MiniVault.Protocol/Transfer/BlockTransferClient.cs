using System.Net.Sockets;

using MiniVault.Protocol.Endpoints;
using MiniVault.Protocol.Messages;
using MiniVault.Protocol.Tcp;

namespace MiniVault.Protocol.Transfer;

public sealed record BlockTransferResult(ProtocolResponse Response, BlockData? Block)
{
    public bool IsSuccess => Response.IsSuccess && Block is not null;
}

/// <summary>Client side of the binary block transfer protocol.</summary>
public sealed class BlockTransferClient
{
    private readonly int maxPayloadBytes;
    private readonly TimeSpan connectTimeout;
    private readonly TimeSpan operationTimeout;

    public BlockTransferClient(
        int maxPayloadBytes = ProtocolConstants.DefaultMaxPayloadBytes,
        TimeSpan? connectTimeout = null,
        TimeSpan? operationTimeout = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPayloadBytes);
        this.maxPayloadBytes = maxPayloadBytes;
        this.connectTimeout = connectTimeout ?? ProtocolConstants.DefaultConnectTimeout;
        this.operationTimeout = operationTimeout ?? ProtocolConstants.DefaultOperationTimeout;
    }

    public Task<ProtocolResponse> PingAsync(NodeEndpoint endpoint, CancellationToken cancellationToken = default) =>
        SendAsync(endpoint, ProtocolCommand.Ping, [], cancellationToken);

    public Task<ProtocolResponse> PutBlockAsync(
        NodeEndpoint endpoint,
        Guid blockId,
        byte[] data,
        string checksum,
        CancellationToken cancellationToken = default)
    {
        var request = new PutBlockRequest(blockId, data.Length, checksum, data);
        return SendAsync(endpoint, ProtocolCommand.PutBlock, request.ToPayload(), cancellationToken);
    }

    public async Task<BlockTransferResult> GetBlockAsync(
        NodeEndpoint endpoint,
        Guid blockId,
        CancellationToken cancellationToken = default)
    {
        var request = new GetBlockRequest(blockId);
        var response = await SendAsync(
            endpoint,
            ProtocolCommand.GetBlock,
            request.ToPayload(),
            cancellationToken);

        if (!response.IsSuccess)
        {
            return new BlockTransferResult(response, null);
        }

        var block = BlockData.Read(response.Data);
        return new BlockTransferResult(response, block);
    }

    public Task<ProtocolResponse> DeleteBlockAsync(
        NodeEndpoint endpoint,
        Guid blockId,
        string clusterSecret,
        CancellationToken cancellationToken = default)
    {
        var request = new DeleteBlockRequest(blockId, clusterSecret);
        return SendAsync(endpoint, ProtocolCommand.DeleteBlock, request.ToPayload(), cancellationToken);
    }

    public Task<ProtocolResponse> CopyBlockAsync(
        NodeEndpoint endpoint,
        Guid blockId,
        NodeEndpoint destination,
        string checksum,
        string clusterSecret,
        CancellationToken cancellationToken = default)
    {
        var request = new CopyBlockRequest(
            blockId,
            destination.Host,
            destination.Port,
            checksum,
            clusterSecret);

        return SendAsync(endpoint, ProtocolCommand.CopyBlock, request.ToPayload(), cancellationToken);
    }

    private async Task<ProtocolResponse> SendAsync(
        NodeEndpoint endpoint,
        ProtocolCommand command,
        byte[] payload,
        CancellationToken cancellationToken)
    {
        if (!endpoint.IsValid)
        {
            throw new ArgumentException($"Invalid node endpoint '{endpoint}'.", nameof(endpoint));
        }

        if (payload.Length > maxPayloadBytes)
        {
            throw new ProtocolException(
                $"Payload of {payload.Length} bytes exceeds the maximum of {maxPayloadBytes}.",
                ProtocolResultCode.InvalidRequest);
        }

        var requestId = Guid.NewGuid();

        using var client = new TcpClient { NoDelay = true };
        using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            connectCts.CancelAfter(connectTimeout);
            try
            {
                await client.ConnectAsync(endpoint.Host, endpoint.Port, connectCts.Token);
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                throw new ProtocolException(
                    $"Timed out connecting to {endpoint}.",
                    null,
                    requestId,
                    exception);
            }
            catch (SocketException exception)
            {
                throw new ProtocolException(
                    $"Could not connect to {endpoint}: {exception.Message}",
                    null,
                    requestId,
                    exception);
            }
        }

        using var operationCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        operationCts.CancelAfter(operationTimeout);

        try
        {
            await using var stream = client.GetStream();
            await ProtocolFrameCodec.WriteFrameAsync(stream, command, requestId, payload, operationCts.Token);
            var frame = await ProtocolFrameCodec.ReadFrameAsync(stream, maxPayloadBytes, operationCts.Token);

            if (frame is null)
            {
                throw new ProtocolException(
                    $"{endpoint} closed the connection before responding.",
                    null,
                    requestId);
            }

            if (frame.Header.Command != ProtocolCommand.Response)
            {
                throw new ProtocolException(
                    $"Expected a RESPONSE frame from {endpoint}, received {frame.Header.Command}.",
                    ProtocolResultCode.InvalidRequest,
                    requestId);
            }

            if (frame.Header.RequestId != requestId)
            {
                throw new ProtocolException(
                    "Response request id does not match the request.",
                    ProtocolResultCode.InvalidRequest,
                    requestId);
            }

            return ProtocolResponse.Read(frame.Payload);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ProtocolException(
                $"Timed out waiting for {endpoint} to respond.",
                null,
                requestId,
                exception);
        }
        catch (IOException exception)
        {
            throw new ProtocolException(
                $"Transfer with {endpoint} failed: {exception.Message}",
                null,
                requestId,
                exception);
        }
    }
}