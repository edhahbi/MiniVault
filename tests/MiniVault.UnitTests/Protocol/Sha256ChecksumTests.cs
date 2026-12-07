using MiniVault.Protocol.Checksums;

namespace MiniVault.UnitTests.Protocol;

public sealed class Sha256ChecksumTests
{
    [Fact]
    public void Compute_KnownInput_ReturnsKnownHash()
    {
        var hash = Sha256Checksum.Compute("abc"u8);

        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", hash);
    }

    [Fact]
    public async Task ComputeAsync_Stream_MatchesSpanOverload()
    {
        var bytes = new byte[1024];
        Random.Shared.NextBytes(bytes);
        await using var stream = new MemoryStream(bytes);

        var hash = await Sha256Checksum.ComputeAsync(stream);

        Assert.Equal(Sha256Checksum.Compute(bytes), hash);
    }

    [Fact]
    public void IsValid_ChecksLengthAndHex()
    {
        Assert.True(Sha256Checksum.IsValid(new string('a', 64)));
        Assert.False(Sha256Checksum.IsValid(null));
        Assert.False(Sha256Checksum.IsValid("abc"));
        Assert.False(Sha256Checksum.IsValid(new string('z', 64)));
    }

    [Fact]
    public void Matches_IsCaseInsensitive()
    {
        var data = "hello"u8;
        var hash = Sha256Checksum.Compute(data);

        Assert.True(Sha256Checksum.Matches(hash.ToUpperInvariant(), data));
        Assert.False(Sha256Checksum.Matches(new string('0', 64), data));
    }
}
