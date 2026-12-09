using Microsoft.Extensions.Options;

using MiniVault.Protocol.Contracts;
using MiniVault.StorageNode.Blocks;
using MiniVault.StorageNode.Configuration;
using MiniVault.StorageNode.Tcp;

namespace MiniVault.StorageNode.Heartbeat;

/// <summary>Registers the node and sends periodic capacity/health heartbeats.</summary>
public sealed class HeartbeatService : BackgroundService
{
    private readonly StorageNodeOptions options;
    private readonly NodeIdentity identity;
    private readonly BlockStore store;
    private readonly TcpBlockServer tcpServer;
    private readonly CoordinatorClient coordinator;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<HeartbeatService> logger;

    public HeartbeatService(
        IOptions<StorageNodeOptions> options,
        NodeIdentity identity,
        BlockStore store,
        TcpBlockServer tcpServer,
        CoordinatorClient coordinator,
        TimeProvider timeProvider,
        ILogger<HeartbeatService> logger)
    {
        this.options = options.Value;
        this.identity = identity;
        this.store = store;
        this.tcpServer = tcpServer;
        this.coordinator = coordinator;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await tcpServer.WaitUntilStartedAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        var interval = TimeSpan.FromSeconds(options.HeartbeatIntervalSeconds);
        var registered = await TryRegisterAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            if (!registered)
            {
                registered = await TryRegisterAsync(stoppingToken);
            }
            else
            {
                var heartbeat = await TryHeartbeatAsync(stoppingToken);
                if (heartbeat is { RegistrationRequired: true })
                {
                    StorageNodeLog.RegistrationRequested(logger, identity.NodeId);
                    registered = await TryRegisterAsync(stoppingToken);
                }
            }

            try
            {
                await Task.Delay(interval, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task<bool> TryRegisterAsync(CancellationToken cancellationToken)
    {
        var request = new NodeRegistrationRequest(
            identity.NodeId,
            identity.AdvertisedHost,
            tcpServer.ListeningPort,
            store.CapacityBytes,
            store.UsedBytes,
            store.BlockIds.ToArray(),
            options.MaxBlockSizeBytes);

        try
        {
            var response = await coordinator.RegisterAsync(request, cancellationToken);
            if (response is null)
            {
                return false;
            }

            StorageNodeLog.Registered(
                logger,
                options.CoordinatorUrl,
                response.ReplicationFactor,
                response.BlockSizeBytes);

            if (response.HeartbeatIntervalSeconds > 0
                && response.HeartbeatIntervalSeconds != options.HeartbeatIntervalSeconds)
            {
                StorageNodeLog.HeartbeatIntervalUpdated(logger, response.HeartbeatIntervalSeconds);
            }

            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception exception)
        {
            StorageNodeLog.RegistrationFailed(logger, options.CoordinatorUrl, exception);
            return false;
        }
    }

    private async Task<NodeHeartbeatResponse?> TryHeartbeatAsync(CancellationToken cancellationToken)
    {
        var request = new NodeHeartbeatRequest(
            identity.NodeId,
            identity.AdvertisedHost,
            tcpServer.ListeningPort,
            timeProvider.GetUtcNow(),
            store.CapacityBytes,
            store.UsedBytes,
            store.BlockCount);

        try
        {
            return await coordinator.HeartbeatAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception exception)
        {
            StorageNodeLog.HeartbeatFailed(logger, identity.NodeId, exception);
            return null;
        }
    }
}