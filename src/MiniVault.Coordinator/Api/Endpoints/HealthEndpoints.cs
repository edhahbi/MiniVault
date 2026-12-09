using System.Security.Cryptography;
using System.Text;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

using MiniVault.Coordinator.Application.Metrics;
using MiniVault.Coordinator.Configuration;

namespace MiniVault.Coordinator.Api.Endpoints;

/// <summary>
/// Small observability surface for the monitoring stack (monitoring/). It never duplicates
/// MiniVault's replication logic: the Coordinator keeps detecting and repairing missing
/// replicas; these endpoints only report the resulting operational state.
/// </summary>
public static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        // Anonymous by design, but limited to liveness and aggregate counts. A shared token
        // can be required through Monitoring:HealthToken for non-private deployments.
        var group = app.MapGroup("/health")
            .WithTags("Health")
            .AllowAnonymous();

        group.MapGet("/live", static () => TypedResults.Ok(new LivenessResponse("ok")));

        group.MapGet("/ready", static async Task<Results<Ok<ClusterHealthResponse>, UnauthorizedHttpResult>> (
                HttpContext context,
                IOptions<MonitoringOptions> options,
                MetricsService metrics,
                TimeProvider clock,
                CancellationToken cancellationToken) =>
            {
                if (!IsAuthorized(context, options.Value))
                {
                    return TypedResults.Unauthorized();
                }

                var health = await metrics.GetHealthAsync(clock.GetUtcNow(), cancellationToken);
                return TypedResults.Ok(health);
            });

        return app;
    }

    private static bool IsAuthorized(HttpContext context, MonitoringOptions options)
    {
        if (options.HealthToken.Length == 0)
        {
            return true;
        }

        if (!context.Request.Headers.TryGetValue(MonitoringOptions.HealthTokenHeader, out var supplied))
        {
            return false;
        }

        var expected = Encoding.UTF8.GetBytes(options.HealthToken);
        var actual = Encoding.UTF8.GetBytes(supplied.ToString());
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }
}