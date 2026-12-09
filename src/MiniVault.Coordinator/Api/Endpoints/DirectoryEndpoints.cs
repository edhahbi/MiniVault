using System.Security.Claims;

using MiniVault.Coordinator.Api.Common;
using MiniVault.Coordinator.Application.Directories;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Api.Endpoints;

public static class DirectoryEndpoints
{
    public static IEndpointRouteBuilder MapDirectoryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/directories")
            .WithTags("Directories")
            .RequireAuthorization();

        group.MapPost("/", async (
                CreateDirectoryRequest request,
                ClaimsPrincipal user,
                DirectoryService directories,
                CancellationToken cancellationToken) =>
            {
                var result = await directories.CreateAsync(user.GetUserId(), request, cancellationToken);
                return result.ToHttpResult(value =>
                    Results.Created($"/api/directories/{value.Id}", value));
            });

        group.MapGet("/by-path", async (
                string? path,
                ClaimsPrincipal user,
                DirectoryService directories,
                CancellationToken cancellationToken) =>
            {
                var result = await directories.GetByPathAsync(user.GetUserId(), path, cancellationToken);
                return result.ToHttpResult();
            });

        group.MapGet("/{id:guid}/children", async (
                Guid id,
                ClaimsPrincipal user,
                DirectoryService directories,
                CancellationToken cancellationToken) =>
            {
                var result = await directories.ListByIdAsync(user.GetUserId(), id, cancellationToken);
                return result.ToHttpResult();
            });

        return app;
    }
}