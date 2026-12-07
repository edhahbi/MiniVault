using Microsoft.AspNetCore.SignalR;

namespace MiniVault.Coordinator.Hubs;

/// <summary>Broadcasts dashboard invalidation events to connected administrators.</summary>
public sealed class DashboardNotifier(
    IHubContext<DashboardHub> hub,
    ILogger<DashboardNotifier> logger)
{
    public async Task NotifyAsync(string reason, CancellationToken cancellationToken = default)
    {
        try
        {
            await hub.Clients.All.SendAsync("dashboardChanged", reason, cancellationToken);
        }
        catch (Exception exception)
        {
            CoordinatorLog.BroadcastFailed(logger, exception);
        }
    }
}
