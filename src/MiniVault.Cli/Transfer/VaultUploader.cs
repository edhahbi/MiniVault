using System.Diagnostics;
using System.Net.Sockets;
using MiniVault.Protocol.Checksums;
using MiniVault.Protocol.Contracts;
using MiniVault.Protocol.Endpoints;
using MiniVault.Protocol.Tcp;
using MiniVault.Protocol.Transfer;

namespace MiniVault.Cli.Transfer;

public sealed record UploadResult(FileResponse File, int BlockCount, TimeSpan Duration);

/// <summary>Splits a local file into blocks and writes each replica directly to its node.</summary>
public sealed class VaultUploader(BlockTransferClient client)
{
    public async Task<UploadResult> UploadAsync(
        VaultApiClient api,
        string localPath,
        string vaultPath,
        Action<string>? progress,
        CancellationToken cancellationToken)
    {
        var info = new FileInfo(localPath);
        if (!info.Exists)
        {
            throw new CliException($"Local file '{localPath}' was not found.");
        }

        var contentHash = await Sha256Checksum.ComputeFileAsync(info.FullName, cancellationToken);
        var plan = await api.InitiateUploadAsync(
            new UploadInitiateRequest(vaultPath, info.Length, contentHash),
            cancellationToken);

        var blocks = plan.Blocks.OrderBy(b => b.Index).ToArray();
        var acknowledgements = new List<BlockAck>(blocks.Length * 2);
        var started = Stopwatch.StartNew();

        await using var stream = new FileStream(
            info.FullName,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        foreach (var block in blocks)
        {
            var buffer = new byte[block.Size];
            await stream.ReadExactlyAsync(buffer, cancellationToken);
            var checksum = Sha256Checksum.Compute(buffer);
            var failures = new List<string>();

            foreach (var destination in block.Destinations)
            {
                var endpoint = new NodeEndpoint(destination.Host, destination.Port);
                try
                {
                    var response = await client.PutBlockAsync(
                        endpoint,
                        block.BlockId,
                        buffer,
                        checksum,
                        cancellationToken);

                    if (!response.IsSuccess)
                    {
                        failures.Add(
                            $"{endpoint} ({response.ResultCode}: {response.Message})");
                        continue;
                    }

                    acknowledgements.Add(
                        new BlockAck(block.BlockId, destination.NodeId, checksum, block.Size));
                }
                catch (Exception exception) when (
                    exception is ProtocolException or IOException or SocketException)
                {
                    failures.Add($"{endpoint} ({exception.Message})");
                }
            }

            if (failures.Count > 0)
            {
                throw new CliException(
                    $"Block {block.Index} could not be written to every replica. "
                    + "The upload remains pending and will be cleaned up by the Coordinator. "
                    + $"Failures: {string.Join("; ", failures)}");
            }

            progress?.Invoke(
                $"block {block.Index + 1}/{blocks.Length} stored on {block.Destinations.Count} node(s)");
        }

        var file = await api.CompleteUploadAsync(
            plan.UploadId,
            new UploadCompleteRequest(acknowledgements),
            cancellationToken);

        return new UploadResult(file, blocks.Length, started.Elapsed);
    }
}
