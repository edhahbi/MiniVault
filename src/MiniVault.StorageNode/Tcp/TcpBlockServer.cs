using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Options;

using MiniVault.Protocol.Endpoints;
using MiniVault.Protocol.Messages;
using MiniVault.Protocol.Tcp;
using MiniVault.Protocol.Transfer;
using MiniVault.StorageNode.Blocks;
using MiniVault.StorageNode.Configuration;
using MiniVault.StorageNode.Heartbeat;

namespace MiniVault.StorageNode.Tcp;

/// <summary>TCP listener for the MiniVault block transfer protocol.</summary>
public sealed class TcpBlockServer : BackgroundService
{
    private readonly StorageNodeOptions options;
    private readonly BlockStore store;
    private readonly NodeIdentity identity;
    private readonly BlockTransferClient transferClient;
    private readonly ILogger<TcpBlockServer> logger;
    private readonly SemaphoreSlim connectionSlots;
    private readonly ConcurrentDictionary<int, Task> activeConnections = new();
    private readonly TaskCompletionSource<int> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int connectionId;

    public TcpBlockServer(
        IOptions<StorageNodeOptions> options,
        BlockStore store,
        NodeIdentity identity,
        BlockTransferClient transferClient,
        ILogger<TcpBlockServer> logger)
    {
        this.options = options.Value;
        this.store = store;
        this.identity = identity;
        this.transferClient = transferClient;
        this.logger = logger;
        connectionSlots = new SemaphoreSlim(this.options.MaxConnections, this.options.MaxConnections);
    }

    public int ListeningPort { get; private set; }

    public async Task WaitUntilStartedAsync(CancellationToken cancellationToken) =>
        await started.Task.WaitAsync(cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var listener = new TcpListener(IPAddress.Any, options.TcpPort);
        try
        {
            listener.Start();
            ListeningPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            started.TrySetResult(ListeningPort);
            StorageNodeLog.Listening(logger, identity.NodeId, ListeningPort);
        }
        catch (Exception exception)
        {
            started.TrySetException(exception);
            throw;
        }

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync(stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (SocketException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }

                if (!connectionSlots.Wait(0, CancellationToken.None))
                {
                    StorageNodeLog.ConnectionLimitReached(logger, client.Client.RemoteEndPoint?.ToString() ?? "unknown");
                    client.Dispose();
                    continue;
                }

                var id = Interlocked.Increment(ref connectionId);
                var task = HandleClientAsync(client, stoppingToken);
                activeConnections[id] = task;
                _ = task.ContinueWith(
                    completed => activeConnections.TryRemove(id, out var removed),
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }
        finally
        {
            listener.Stop();
            started.TrySetCanceled(stoppingToken);

            try
            {
                await Task.WhenAll(activeConnections.Values);
            }
            catch (Exception)
            {
                // Handlers log their own failures.
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken stoppingToken)
    {
        var remote = client.Client.RemoteEndPoint?.ToString() ?? "unknown";

        try
        {
            client.NoDelay = true;
            await using var stream = client.GetStream();

            while (!stoppingToken.IsCancellationRequested)
            {
                ProtocolFrame? frame;
                using (var idleTimeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken))
                {
                    idleTimeout.CancelAfter(TimeSpan.FromSeconds(options.ConnectionIdleTimeoutSeconds));
                    try
                    {
                        frame = await ProtocolFrameCodec.ReadFrameAsync(
                            stream,
                            options.MaxPayloadBytes,
                            idleTimeout.Token);
                    }
                    catch (ProtocolException exception)
                    {
                        StorageNodeLog.MalformedFrame(logger, exception.Message);
                        if (exception.RequestId is { } requestId)
                        {
                            await TryWriteResponseAsync(
                                stream,
                                requestId,
                                ProtocolResponse.Error(exception.ResultCode ?? ProtocolResultCode.InvalidRequest, exception.Message),
                                stoppingToken);
                        }

                        break;
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (IOException exception)
                    {
                        StorageNodeLog.ConnectionClosed(logger, remote, exception.Message);
                        break;
                    }
                }

                if (frame is null)
                {
                    break;
                }

                var response = await DispatchAsync(frame, remote, stoppingToken);
                await TryWriteResponseAsync(stream, frame.Header.RequestId, response, stoppingToken);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            StorageNodeLog.ConnectionError(logger, remote, exception);
        }
        finally
        {
            client.Dispose();
            connectionSlots.Release();
        }
    }

    private async Task<ProtocolResponse> DispatchAsync(
        ProtocolFrame frame,
        string remote,
        CancellationToken cancellationToken)
    {
        try
        {
            return frame.Header.Command switch
            {
                ProtocolCommand.PutBlock => await HandlePutBlockAsync(frame.Payload, cancellationToken),
                ProtocolCommand.GetBlock => await HandleGetBlockAsync(frame.Payload, cancellationToken),
                ProtocolCommand.DeleteBlock => await HandleDeleteBlockAsync(frame.Payload, remote, cancellationToken),
                ProtocolCommand.CopyBlock => await HandleCopyBlockAsync(frame.Payload, remote, cancellationToken),
                ProtocolCommand.Ping => HandlePing(frame.Payload),
                _ => ProtocolResponse.Error(ProtocolResultCode.InvalidRequest, "Unknown command."),
            };
        }
        catch (ProtocolException exception)
        {
            return ProtocolResponse.Error(
                exception.ResultCode ?? ProtocolResultCode.InvalidRequest,
                exception.Message);
        }
        catch (Exception exception)
        {
            StorageNodeLog.ConnectionError(logger, remote, exception);
            return ProtocolResponse.Error(ProtocolResultCode.InternalError, "Internal node error.");
        }
    }

    private async Task<ProtocolResponse> HandlePutBlockAsync(
        byte[] payload,
        CancellationToken cancellationToken)
    {
        var request = PutBlockRequest.Read(payload);
        if (request.Data.Length > options.MaxBlockSizeBytes)
        {
            StorageNodeLog.BlockTooLarge(logger, request.BlockId);
            return ProtocolResponse.Error(ProtocolResultCode.InvalidRequest, "Block exceeds the maximum block size.");
        }

        var result = await store.PutAsync(request.BlockId, request.Data, request.Checksum, cancellationToken);
        return result.Status switch
        {
            BlockStorePutStatus.Ok => ProtocolResponse.Ok(result.Message ?? "Block stored."),
            BlockStorePutStatus.AlreadyExists => ProtocolResponse.Error(ProtocolResultCode.AlreadyExists, result.Message ?? "Block already exists."),
            BlockStorePutStatus.ChecksumMismatch => ProtocolResponse.Error(ProtocolResultCode.ChecksumMismatch, result.Message ?? "Checksum mismatch."),
            BlockStorePutStatus.InsufficientSpace => ProtocolResponse.Error(ProtocolResultCode.InsufficientSpace, result.Message ?? "Insufficient space."),
            BlockStorePutStatus.IOError => ProtocolResponse.Error(ProtocolResultCode.InternalError, result.Message ?? "Storage I/O error."),
            _ => ProtocolResponse.Error(ProtocolResultCode.InvalidRequest, result.Message ?? "Invalid request."),
        };
    }

    private async Task<ProtocolResponse> HandleGetBlockAsync(
        byte[] payload,
        CancellationToken cancellationToken)
    {
        var request = GetBlockRequest.Read(payload);
        var result = await store.GetAsync(request.BlockId, cancellationToken);
        if (result.Status == BlockStoreGetStatus.IOError)
        {
            return ProtocolResponse.Error(ProtocolResultCode.InternalError, "Storage I/O error.");
        }

        if (result.Status != BlockStoreGetStatus.Ok || result.Data is null || result.Checksum is null)
        {
            StorageNodeLog.BlockNotFound(logger, request.BlockId);
            return ProtocolResponse.Error(ProtocolResultCode.NotFound, "Block not found.");
        }

        var blockData = new BlockData(result.Data.Length, result.Checksum, result.Data);
        return ProtocolResponse.Ok("OK", blockData.ToPayload());
    }

    private async Task<ProtocolResponse> HandleDeleteBlockAsync(
        byte[] payload,
        string remote,
        CancellationToken cancellationToken)
    {
        var request = DeleteBlockRequest.Read(payload);
        if (!IsClusterSecretValid(request.ClusterSecret))
        {
            StorageNodeLog.UnauthorizedCommand(logger, nameof(ProtocolCommand.DeleteBlock), remote);
            return ProtocolResponse.Error(ProtocolResultCode.Unauthorized, "Invalid cluster secret.");
        }

        var existed = await store.DeleteAsync(request.BlockId, cancellationToken);
        return ProtocolResponse.Ok(existed ? "Block deleted." : "Block was already absent.");
    }

    private async Task<ProtocolResponse> HandleCopyBlockAsync(
        byte[] payload,
        string remote,
        CancellationToken cancellationToken)
    {
        var request = CopyBlockRequest.Read(payload);
        if (!IsClusterSecretValid(request.ClusterSecret))
        {
            StorageNodeLog.UnauthorizedCommand(logger, nameof(ProtocolCommand.CopyBlock), remote);
            return ProtocolResponse.Error(ProtocolResultCode.Unauthorized, "Invalid cluster secret.");
        }

        var destination = new NodeEndpoint(request.DestinationHost, request.DestinationPort);
        var destinationText = destination.ToString();
        if (!destination.IsValid)
        {
            StorageNodeLog.InvalidCopyDestination(logger, destinationText, "Endpoint is not valid.");
            return ProtocolResponse.Error(ProtocolResultCode.InvalidRequest, "Invalid copy destination.");
        }

        var local = await store.GetAsync(request.BlockId, cancellationToken);
        if (local.Status == BlockStoreGetStatus.IOError)
        {
            return ProtocolResponse.Error(ProtocolResultCode.InternalError, "Storage I/O error.");
        }

        if (local.Status != BlockStoreGetStatus.Ok || local.Data is null || local.Checksum is null)
        {
            StorageNodeLog.BlockNotFound(logger, request.BlockId);
            return ProtocolResponse.Error(ProtocolResultCode.NotFound, "Source block not found.");
        }

        if (!string.Equals(local.Checksum, request.Checksum, StringComparison.OrdinalIgnoreCase))
        {
            StorageNodeLog.BlockChecksumMismatch(logger, request.BlockId);
            return ProtocolResponse.Error(ProtocolResultCode.ChecksumMismatch, "Source block checksum does not match metadata.");
        }

        StorageNodeLog.CopyStarted(logger, request.BlockId, destinationText);
        try
        {
            var copyResult = await transferClient.PutBlockAsync(
                destination,
                request.BlockId,
                local.Data,
                local.Checksum,
                cancellationToken);

            if (!copyResult.IsSuccess)
            {
                StorageNodeLog.CopyFailed(logger, request.BlockId, destinationText, copyResult.Message);
                return new ProtocolResponse(
                    copyResult.ResultCode,
                    $"Copy failed: {copyResult.Message}",
                    []);
            }

            StorageNodeLog.CopySucceeded(logger, request.BlockId, destinationText);
            return ProtocolResponse.Ok("Block copied.");
        }
        catch (ProtocolException exception)
        {
            StorageNodeLog.CopyFailed(logger, request.BlockId, destinationText, exception.Message);
            return ProtocolResponse.Error(ProtocolResultCode.InternalError, exception.Message);
        }
    }

    private static ProtocolResponse HandlePing(byte[] payload)
    {
        if (payload.Length != 0)
        {
            return ProtocolResponse.Error(ProtocolResultCode.InvalidRequest, "PING payload must be empty.");
        }

        return ProtocolResponse.Ok("PONG");
    }

    private async Task TryWriteResponseAsync(
        Stream stream,
        Guid requestId,
        ProtocolResponse response,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = response.ToPayload();
            if (payload.Length > options.MaxPayloadBytes)
            {
                payload = ProtocolResponse
                    .Error(ProtocolResultCode.InternalError, "Response exceeds the maximum payload size.")
                    .ToPayload();
            }

            await ProtocolFrameCodec.WriteFrameAsync(
                stream,
                ProtocolCommand.Response,
                requestId,
                payload,
                cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or OperationCanceledException)
        {
            StorageNodeLog.ConnectionClosed(logger, "client", exception.Message);
        }
    }

    private bool IsClusterSecretValid(string provided)
    {
        var expected = Encoding.UTF8.GetBytes(options.ClusterSecret);
        var actual = Encoding.UTF8.GetBytes(provided);
        return expected.Length == actual.Length
            && CryptographicOperations.FixedTimeEquals(expected, actual);
    }
}