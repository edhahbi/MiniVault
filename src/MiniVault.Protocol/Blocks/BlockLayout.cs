namespace MiniVault.Protocol.Blocks;

/// <summary>A logical block's position inside a file.</summary>
public readonly record struct BlockRange(int Index, long Offset, int Length);

/// <summary>Deterministic fixed-size block splitting shared by the Coordinator and the CLI.</summary>
public static class BlockLayout
{
    public const int DefaultBlockSizeBytes = 4 * 1024 * 1024;

    public static IReadOnlyList<BlockRange> Split(long fileSize, int blockSizeBytes)
    {
        if (fileSize < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fileSize), "File size cannot be negative.");
        }

        if (blockSizeBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(blockSizeBytes), "Block size must be positive.");
        }

        if (fileSize == 0)
        {
            return [];
        }

        var blockCount = (fileSize + blockSizeBytes - 1) / blockSizeBytes;
        if (blockCount > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(fileSize), "File produces too many blocks.");
        }

        var blocks = new BlockRange[(int)blockCount];
        for (var index = 0; index < blocks.Length; index++)
        {
            var offset = (long)index * blockSizeBytes;
            var length = (int)Math.Min(blockSizeBytes, fileSize - offset);
            blocks[index] = new BlockRange(index, offset, length);
        }

        return blocks;
    }

    public static int GetBlockCount(long fileSize, int blockSizeBytes) =>
        Split(fileSize, blockSizeBytes).Count;

    public static int GetBlockLength(long fileSize, int blockSizeBytes, int index)
    {
        var blocks = Split(fileSize, blockSizeBytes);
        if (index < 0 || index >= blocks.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        return blocks[index].Length;
    }
}
