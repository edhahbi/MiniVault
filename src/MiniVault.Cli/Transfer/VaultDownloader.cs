using System.Diagnostics;
using System.Net.Sockets;
using MiniVault.Protocol.Checksums;
using MiniVault.Protocol.Contracts;
using MiniVault.Protocol.Endpoints;
using MiniVault.Protocol.Tcp;
using MiniVault.Protocol.Transfer;

namespace MiniVault.Cli.Transfer;

public sealed record DownloadResult(
    long Size,
    string ContentHash,
    int BlockCount,
    TimeSpan Duration);

/// <summary>Fetches each block from the best available replica and verifies the whole file.</summary>
public sealed class VaultDownloader(BlockTransferClient client)
{
    public async Task<DownloadResult> DownloadAsync(
        VaultApiClient api,
        string vaultPath,
        string localPath,
        Action<string>? progress,
        CancellationToken cancellationToken)
    {
        var file = await api.GetFileByPathAsync(vaultPath, cancellationToken);
        var plan = await api.GetDownloadPlanAsync(file.Id, cancellationToken);

        var fullPath = Path.GetFullPath(localPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporaryPath = fullPath + ".part-" + Guid.NewGuid().ToString("N")[..8];
        var started = Stopwatch.StartNew();

        try
        {
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 64 * 1024,
                FileOptions.Asynchronous))
            {
                var blocks = plan.Blocks.OrderBy(b => b.Index).ToArray();
                foreach (var block in blocks)
                {
                    var data = await FetchBlockAsync(block, cancellationToken);
                    await stream.WriteAsync(data, cancellationToken);
                    progress?.Invoke(
                        $"block {block.Index + 1}/{blocks.Length} read from a healthy replica");
                }
            }

            var actualHash = await Sha256Checksum.ComputeFileAsync(
                temporaryPath,
                cancellationToken);

            if (!string.Equals(actualHash, plan.ContentHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new CliException(
                    $"Downloaded file hash '{actualHash}' does not match the expected "
                    + $"hash '{plan.ContentHash}'. The file was discarded.");
            }

            File.Move(temporaryPath, fullPath, overwrite: true);
            return new DownloadResult(plan.Size, actualHash, plan.Blocks.Count, started.Elapsed);
        }
        catch
        {
            TryDelete(temporaryPath);
            throw;
        }
    }

    private async Task<byte[]> FetchBlockAsync(
        DownloadBlockPlan block,
        CancellationToken cancellationToken)
    {
        var failures = new List<string>();

        foreach (var replica in block.Replicas)
        {
            var endpoint = new NodeEndpoint(replica.Host, replica.Port);
            try
            {
                var result = await client.GetBlockAsync(
                    endpoint,
                    block.BlockId,
                    cancellationToken);

                if (!result.IsSuccess || result.Block is null)
                {
                    failures.Add(
                        $"{endpoint} ({result.Response.ResultCode}: {result.Response.Message})");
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
            catch (Exception exception) when (
                exception is ProtocolException or IOException or SocketException)
            {
                failures.Add($"{endpoint} ({exception.Message})");
            }
        }

        throw new CliException(
            $"Block {block.Index} is unavailable from every known replica. "
            + $"Failures: {string.Join("; ", failures)}");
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
            // Best effort; the partial file is harmless.
        }
    }
}
