using Microsoft.Extensions.Options;

using MiniVault.Coordinator.Api.Common;
using MiniVault.Coordinator.Application.Metrics;
using MiniVault.Coordinator.Application.Nodes;
using MiniVault.Coordinator.Configuration;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Api.Endpoints;

public static class ClusterEndpoints
{
    public static IEndpointRouteBuilder MapClusterEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/cluster").WithTags("Cluster");

        group.MapPost("/nodes/register", async Task<IResult> (
                NodeRegistrationRequest request,
                HttpContext context,
                IOptions<ClusterOptions> options,
                NodeRegistry nodes,
                CancellationToken cancellationToken) =>
            {
                if (!ClusterSecret.IsValid(context, options))
                {
                    return Problems.Unauthorized("Invalid cluster secret.");
                }

                var result = await nodes.RegisterAsync(request, cancellationToken);
                return result.ToHttpResult();
            })
            .AllowAnonymous();

        group.MapPost("/nodes/heartbeat", async Task<IResult> (
                NodeHeartbeatRequest request,
                HttpContext context,
                IOptions<ClusterOptions> options,
                NodeRegistry nodes,
                CancellationToken cancellationToken) =>
            {
                if (!ClusterSecret.IsValid(context, options))
                {
                    return Problems.Unauthorized("Invalid cluster secret.");
                }

                return TypedResults.Ok(await nodes.HeartbeatAsync(request, cancellationToken));
            })
            .AllowAnonymous();

        group.MapGet("/summary", async (MetricsService metrics, CancellationToken cancellationToken) =>
                TypedResults.Ok(await metrics.GetStatusAsync(cancellationToken)))
            .RequireAuthorization();

        var admin = group.MapGroup(string.Empty).RequireAuthorization("AdminOnly");

        admin.MapGet("/status", async (MetricsService metrics, CancellationToken cancellationToken) =>
            TypedResults.Ok(await metrics.GetStatusAsync(cancellationToken)));

        admin.MapGet("/nodes", async (MetricsService metrics, CancellationToken cancellationToken) =>
            TypedResults.Ok(await metrics.GetNodesAsync(cancellationToken)));

        admin.MapGet("/metrics", async (MetricsService metrics, CancellationToken cancellationToken) =>
            TypedResults.Ok(await metrics.GetMetricsAsync(cancellationToken)));

        admin.MapGet("/repairs", async (
                MetricsService metrics,
                CancellationToken cancellationToken) =>
            TypedResults.Ok(await metrics.GetRepairsAsync(100, cancellationToken)));

        admin.MapGet("/under-replicated", async (
                MetricsService metrics,
                CancellationToken cancellationToken) =>
            TypedResults.Ok(await metrics.GetUnderReplicatedBlocksAsync(cancellationToken)));

        return app;
    }
}