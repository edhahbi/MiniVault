using System.Security.Claims;
using MiniVault.Coordinator.Api.Common;
using MiniVault.Coordinator.Application.Files;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Api.Endpoints;

public static class FileEndpoints
{
    public static IEndpointRouteBuilder MapFileEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/files")
            .WithTags("Files")
            .RequireAuthorization();

        group.MapGet("/by-path", async (
                string? path,
                ClaimsPrincipal user,
                FileService files,
                CancellationToken cancellationToken) =>
            {
                var result = await files.GetByPathAsync(
                    user.GetUserId(),
                    path,
                    includeBlocks: true,
                    cancellationToken);
                return result.ToHttpResult();
            });

        group.MapGet("/{id:guid}", async (
                Guid id,
                ClaimsPrincipal user,
                FileService files,
                CancellationToken cancellationToken) =>
            {
                var result = await files.GetAsync(
                    user.GetUserId(),
                    id,
                    includeBlocks: true,
                    cancellationToken);
                return result.ToHttpResult();
            });

        group.MapGet("/{id:guid}/download-plan", async (
                Guid id,
                ClaimsPrincipal user,
                FileService files,
                CancellationToken cancellationToken) =>
            {
                var result = await files.GetDownloadPlanAsync(user.GetUserId(), id, cancellationToken);
                return result.ToHttpResult();
            });

        group.MapPost("/upload/initiate", async (
                UploadInitiateRequest request,
                ClaimsPrincipal user,
                UploadService uploads,
                CancellationToken cancellationToken) =>
            {
                var result = await uploads.InitiateAsync(user.GetUserId(), request, cancellationToken);
                return result.ToHttpResult(value =>
                    Results.Created($"/api/files/upload/{value.UploadId}", value));
            });

        group.MapPost("/upload/{id:guid}/complete", async (
                Guid id,
                UploadCompleteRequest request,
                ClaimsPrincipal user,
                UploadService uploads,
                CancellationToken cancellationToken) =>
            {
                var result = await uploads.CompleteAsync(user.GetUserId(), id, request, cancellationToken);
                return result.ToHttpResult();
            });

        group.MapDelete("/{id:guid}", async (
                Guid id,
                ClaimsPrincipal user,
                FileDeletionService deletion,
                CancellationToken cancellationToken) =>
            {
                var result = await deletion.DeleteAsync(user.GetUserId(), id, cancellationToken);
                return result.ToHttpResult(_ => TypedResults.NoContent());
            });

        return app;
    }
}
