using MiniVault.Protocol.Blocks;

namespace MiniVault.UnitTests.Protocol;

public sealed class BlockLayoutTests
{
    private const int MiB = 1024 * 1024;

    [Fact]
    public void Split_EmptyFile_ReturnsNoBlocks()
    {
        var blocks = BlockLayout.Split(0, 4 * MiB);

        Assert.Empty(blocks);
    }

    [Fact]
    public void Split_FileSmallerThanBlock_ReturnsSingleBlock()
    {
        var blocks = BlockLayout.Split(123, 4 * MiB);

        var block = Assert.Single(blocks);
        Assert.Equal(0, block.Index);
        Assert.Equal(0, block.Offset);
        Assert.Equal(123, block.Length);
    }

    [Fact]
    public void Split_FileExactlyOneBlock_ReturnsSingleFullBlock()
    {
        var blocks = BlockLayout.Split(4 * MiB, 4 * MiB);

        var block = Assert.Single(blocks);
        Assert.Equal(4 * MiB, block.Length);
    }

    [Fact]
    public void Split_TenMiBFile_ReturnsFourFourTwo()
    {
        var blocks = BlockLayout.Split(10 * MiB, 4 * MiB);

        Assert.Equal(3, blocks.Count);
        Assert.Equal(4 * MiB, blocks[0].Length);
        Assert.Equal(4 * MiB, blocks[1].Length);
        Assert.Equal(2 * MiB, blocks[2].Length);
        Assert.Equal(0, blocks[0].Offset);
        Assert.Equal(4 * MiB, blocks[1].Offset);
        Assert.Equal(8 * MiB, blocks[2].Offset);
    }

    [Fact]
    public void GetBlockLength_OutOfRange_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BlockLayout.GetBlockLength(10, 4, 3));
    }

    [Fact]
    public void Split_NegativeSize_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BlockLayout.Split(-1, 4));
    }

    [Fact]
    public void Split_ZeroBlockSize_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BlockLayout.Split(10, 0));
    }
}
