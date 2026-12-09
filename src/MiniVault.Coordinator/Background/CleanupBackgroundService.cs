using Microsoft.Extensions.Options;

using MiniVault.Coordinator.Application.Maintenance;
using MiniVault.Coordinator.Configuration;

namespace MiniVault.Coordinator.Background;

public sealed class CleanupBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<ClusterOptions> options,
    TimeProvider timeProvider,
    ILogger<CleanupBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(
            TimeSpan.FromSeconds(options.Value.CleanupIntervalSeconds),
            timeProvider);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var cleanup = scope.ServiceProvider.GetRequiredService<CleanupService>();
                await cleanup.CleanupAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                CoordinatorLog.BackgroundServiceFailed(logger, nameof(CleanupBackgroundService), exception);
            }
        }
    }
}