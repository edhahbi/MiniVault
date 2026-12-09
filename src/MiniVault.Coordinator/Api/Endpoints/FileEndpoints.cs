using System.Security.Claims;

using Microsoft.Net.Http.Headers;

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
                var result = await uploads.InitiateAsync(user.GetUserId(), request, idempotencyKey: null, cancellationToken);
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

        group.MapPut("/upload", async Task<IResult> (
                string? path,
                HttpContext context,
                ClaimsPrincipal user,
                VaultFileTransferService transfer,
                CancellationToken cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    return Problems.Create(
                        400,
                        "uploads.invalid-path",
                        "A target path is required.");
                }

                var result = await transfer.UploadAsync(
                    user.GetUserId(),
                    path,
                    context.Request.Body,
                    progress: null,
                    cancellationToken);

                return result.ToHttpResult(value =>
                    Results.Created($"/api/files/{value.Id}", value));
            })
            .WithSummary("Upload a file from a raw request body")
            .WithDescription(
                "Streams the request body to the storage nodes, splits it into blocks and "
                + "completes the upload. Send application/octet-stream and pass the target "
                + "vault path in the query string.");

        group.MapGet("/{id:guid}/content", async Task<IResult> (
                Guid id,
                ClaimsPrincipal user,
                FileService files,
                VaultFileTransferService transfer,
                HttpContext context,
                CancellationToken cancellationToken) =>
            {
                var metadata = await files.GetAsync(
                    user.GetUserId(),
                    id,
                    includeBlocks: false,
                    cancellationToken);

                if (!metadata.IsSuccess || metadata.Value is null)
                {
                    return metadata.ToHttpResult();
                }

                var file = metadata.Value;
                context.Response.ContentType = "application/octet-stream";
                context.Response.ContentLength = file.Size;
                context.Response.Headers.ContentDisposition =
                    new ContentDispositionHeaderValue("attachment")
                    {
                        FileNameStar = file.Name,
                    }.ToString();

                var result = await transfer.DownloadAsync(
                    user.GetUserId(),
                    id,
                    context.Response.Body,
                    cancellationToken);

                if (!result.IsSuccess)
                {
                    // Response headers are already sent, so abort the response instead of
                    // appending a ProblemDetails document to the file content.
                    throw new InvalidOperationException(result.Error?.Message);
                }

                return Results.Empty;
            })
            .WithSummary("Download a file");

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