using System.Buffers;
using System.Net.Sockets;
using System.Security.Cryptography;

using Microsoft.Extensions.Options;

using MiniVault.Coordinator.Application.Common;
using MiniVault.Coordinator.Configuration;
using MiniVault.Coordinator.Infrastructure.StorageNodeClients;
using MiniVault.Protocol.Checksums;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Application.Files;

public sealed record VaultUploadProgress(
    int BlockIndex,
    int BlockCount,
    long BytesTransferred,
    long TotalBytes);

public sealed record VaultDownloadResult(long Size, int BlockCount, string ContentHash);

/// <summary>
/// Moves file content between an HTTP stream and the storage nodes. The Coordinator
/// never keeps file content: uploads are spooled to a temporary file only long enough
/// to hash and split them into blocks.
/// </summary>
internal sealed class VaultFileTransferService(
    UploadService uploads,
    FileService files,
    NodeTransfer transfer,
    IOptions<ClusterOptions> clusterOptions,
    ILogger<VaultFileTransferService> logger)
{
    private const int CopyBufferSize = 64 * 1024;

    public async Task<ServiceResult<FileResponse>> UploadAsync(
        Guid ownerId,
        string path,
        Stream content,
        IProgress<VaultUploadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var options = clusterOptions.Value;
        var temporaryPath = Path.Combine(
            Path.GetTempPath(),
            $"minivault-upload-{Guid.NewGuid():N}.tmp");

        try
        {
            var spooled = await SpoolAsync(
                content,
                temporaryPath,
                options.MaxFileSizeBytes,
                cancellationToken);

            if (!spooled.IsSuccess)
            {
                return ServiceResult<FileResponse>.Fail(
                    spooled.Error!.Code,
                    spooled.Error.Message,
                    spooled.Error.StatusCode);
            }

            var (size, contentHash) = spooled.Value;
            var initiated = await uploads.InitiateAsync(
                ownerId,
                new UploadInitiateRequest(path, size, contentHash),
                idempotencyKey: null,
                cancellationToken);

            if (!initiated.IsSuccess || initiated.Value is null)
            {
                return ServiceResult<FileResponse>.Fail(
                    initiated.Error!.Code,
                    initiated.Error.Message,
                    initiated.Error.StatusCode);
            }

            var plan = initiated.Value;
            var blocks = plan.Blocks.OrderBy(block => block.Index).ToArray();
            var acknowledgements = new List<BlockAck>(
                blocks.Sum(block => block.Destinations.Count));

            await using var stream = new FileStream(
                temporaryPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                CopyBufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            var transferred = 0L;
            foreach (var block in blocks)
            {
                var data = new byte[block.Size];
                await stream.ReadExactlyAsync(data, cancellationToken);
                var checksum = Sha256Checksum.Compute(data);

                foreach (var destination in block.Destinations)
                {
                    var response = await transfer.PutBlockAsync(
                        destination.Host,
                        destination.Port,
                        block.BlockId,
                        data,
                        checksum,
                        cancellationToken);

                    if (!response.IsSuccess)
                    {
                        return ServiceResult<FileResponse>.Fail(
                            "uploads.node-write-failed",
                            $"Block {block.Index + 1} could not be stored on every replica. "
                            + "The upload remains pending and will be cleaned up automatically.",
                            503);
                    }

                    acknowledgements.Add(
                        new BlockAck(block.BlockId, destination.NodeId, checksum, block.Size));
                }

                transferred += block.Size;
                progress?.Report(
                    new VaultUploadProgress(
                        block.Index + 1,
                        blocks.Length,
                        transferred,
                        size));
            }

            var completed = await uploads.CompleteAsync(
                ownerId,
                plan.UploadId,
                new UploadCompleteRequest(acknowledgements),
                cancellationToken);

            if (completed.IsSuccess && completed.Value is not null)
            {
                CoordinatorLog.StreamUploadCompleted(
                    logger,
                    completed.Value.Id,
                    size,
                    blocks.Length);
            }

            return completed;
        }
        finally
        {
            TryDelete(temporaryPath);
        }
    }

    public async Task<ServiceResult<VaultDownloadResult>> DownloadAsync(
        Guid ownerId,
        Guid fileId,
        Stream destination,
        CancellationToken cancellationToken)
    {
        var planResult = await files.GetDownloadPlanAsync(ownerId, fileId, cancellationToken);
        if (!planResult.IsSuccess || planResult.Value is null)
        {
            return ServiceResult<VaultDownloadResult>.Fail(
                planResult.Error!.Code,
                planResult.Error.Message,
                planResult.Error.StatusCode);
        }

        var plan = planResult.Value;
        var blocks = plan.Blocks.OrderBy(block => block.Index).ToArray();
        List<string> failures = [];

        foreach (var block in blocks)
        {
            var data = await FetchBlockAsync(block, failures, cancellationToken);
            if (data is null)
            {
                return ServiceResult<VaultDownloadResult>.Fail(
                    "files.block-unavailable",
                    $"Block {block.Index + 1} is unavailable from every known replica. "
                    + $"Failures: {string.Join("; ", failures)}",
                    503);
            }

            await destination.WriteAsync(data, cancellationToken);
        }

        CoordinatorLog.StreamDownloadCompleted(logger, fileId, plan.Size, blocks.Length);
        return ServiceResult<VaultDownloadResult>.Ok(
            new VaultDownloadResult(plan.Size, blocks.Length, plan.ContentHash));
    }

    private async Task<byte[]?> FetchBlockAsync(
        DownloadBlockPlan block,
        List<string> failures,
        CancellationToken cancellationToken)
    {
        foreach (var replica in block.Replicas)
        {
            var endpoint = $"{replica.Host}:{replica.Port}";
            try
            {
                var result = await transfer.GetBlockAsync(
                    replica.Host,
                    replica.Port,
                    block.BlockId,
                    cancellationToken);

                if (!result.IsSuccess || result.Block is null)
                {
                    failures.Add($"{endpoint} ({result.Response.ResultCode}: {result.Response.Message})");
                    continue;
                }

                if (result.Block.Data.Length != block.Size)
                {
                    failures.Add(
                        $"{endpoint} (expected {block.Size} bytes, received {result.Block.Data.Length})");
                    continue;
                }

                if (!Sha256Checksum.Matches(block.Checksum, result.Block.Data))
                {
                    failures.Add($"{endpoint} (checksum mismatch)");
                    continue;
                }

                return result.Block.Data;
            }
            catch (Exception exception) when (exception is IOException or SocketException)
            {
                failures.Add($"{endpoint} ({exception.Message})");
            }
        }

        return null;
    }

    private static async Task<ServiceResult<(long Size, string ContentHash)>> SpoolAsync(
        Stream content,
        string path,
        long maxFileSizeBytes,
        CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(CopyBufferSize);
        try
        {
            await using var file = new FileStream(
                path,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                CopyBufferSize,
                FileOptions.Asynchronous);

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var size = 0L;
            int read;

            while ((read = await content.ReadAsync(buffer.AsMemory(0, CopyBufferSize), cancellationToken)) > 0)
            {
                size += read;
                if (size > maxFileSizeBytes)
                {
                    return ServiceResult<(long, string)>.Fail(
                        "uploads.file-too-large",
                        $"File size exceeds the maximum of {maxFileSizeBytes} bytes.",
                        400);
                }

                hash.AppendData(buffer, 0, read);
                await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }

            var contentHash = Convert.ToHexStringLower(hash.GetHashAndReset());
            return ServiceResult<(long, string)>.Ok((size, contentHash));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // The temporary file is best-effort; the OS cleans its temp directory.
        }
    }
}