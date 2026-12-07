using System.Security.Cryptography;

namespace MiniVault.Protocol.Checksums;

/// <summary>SHA-256 helpers used for block and whole-file integrity.</summary>
public static class Sha256Checksum
{
    public const int HexLength = 64;

    public static string Compute(ReadOnlySpan<byte> data) =>
        Convert.ToHexStringLower(SHA256.HashData(data));

    public static async Task<string> ComputeAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        using var sha256 = SHA256.Create();
        var hash = await sha256.ComputeHashAsync(stream, cancellationToken);
        return Convert.ToHexStringLower(hash);
    }

    public static async Task<string> ComputeFileAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 64 * 1024,
            useAsync: true);

        return await ComputeAsync(stream, cancellationToken);
    }

    public static bool IsValid(string? checksum) =>
        checksum is { Length: HexLength } && checksum.All(Uri.IsHexDigit);

    public static bool Matches(string expected, ReadOnlySpan<byte> data) =>
        IsValid(expected)
        && string.Equals(expected, Compute(data), StringComparison.OrdinalIgnoreCase);
}
