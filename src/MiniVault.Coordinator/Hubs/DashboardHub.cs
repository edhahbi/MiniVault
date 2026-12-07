using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace MiniVault.Coordinator.Hubs;

[Authorize(Roles = "Admin")]
public sealed class DashboardHub : Hub;
