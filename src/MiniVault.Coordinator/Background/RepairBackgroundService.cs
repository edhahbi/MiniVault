using Microsoft.Extensions.Options;

using MiniVault.Coordinator.Application.Replication;
using MiniVault.Coordinator.Configuration;

namespace MiniVault.Coordinator.Background;

public sealed class RepairBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<ClusterOptions> options,
    TimeProvider timeProvider,
    ILogger<RepairBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(
            TimeSpan.FromSeconds(options.Value.RepairScanIntervalSeconds),
            timeProvider);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var repairService = scope.ServiceProvider.GetRequiredService<RepairService>();
                await repairService.ScanAndRepairAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                CoordinatorLog.BackgroundServiceFailed(logger, nameof(RepairBackgroundService), exception);
            }
        }
    }
}