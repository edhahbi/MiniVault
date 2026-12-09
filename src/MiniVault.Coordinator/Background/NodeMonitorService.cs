using Microsoft.Extensions.Options;

using MiniVault.Coordinator.Application.Nodes;
using MiniVault.Coordinator.Configuration;

namespace MiniVault.Coordinator.Background;

public sealed class NodeMonitorService(
    IServiceScopeFactory scopeFactory,
    IOptions<ClusterOptions> options,
    TimeProvider timeProvider,
    ILogger<NodeMonitorService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(
            TimeSpan.FromSeconds(options.Value.NodeMonitorIntervalSeconds),
            timeProvider);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var registry = scope.ServiceProvider.GetRequiredService<NodeRegistry>();
                await registry.MonitorAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                CoordinatorLog.BackgroundServiceFailed(logger, nameof(NodeMonitorService), exception);
            }
        }
    }
}