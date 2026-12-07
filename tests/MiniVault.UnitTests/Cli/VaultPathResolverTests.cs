using MiniVault.Cli;

namespace MiniVault.UnitTests.CliTests;

public sealed class VaultPathResolverTests
{
    [Theory]
    [InlineData("/documents", "/reports", "/reports")]
    [InlineData("/documents", "reports", "/documents/reports")]
    [InlineData("/documents", "reports/2026", "/documents/reports/2026")]
    [InlineData("/documents", ".", "/documents")]
    [InlineData("/documents", "..", "/")]
    [InlineData("/documents", "../archive", "/archive")]
    [InlineData("/documents", "../../archive", "/archive")]
    [InlineData("/documents", "", "/documents")]
    [InlineData("/documents", "reports\\2026", "/documents/reports/2026")]
    [InlineData("/", "documents", "/documents")]
    public void Resolve_CombinesAgainstWorkingDirectory(
        string workingDirectory,
        string path,
        string expected)
    {
        Assert.Equal(expected, VaultPathResolver.Resolve(workingDirectory, path));
    }

    [Fact]
    public void ResolveUploadPath_MissingRemotePath_UsesWorkingDirectoryAndFileName()
    {
        Assert.Equal(
            "/documents/report.pdf",
            VaultPathResolver.ResolveUploadPath("/documents", "report.pdf", null));
    }

    [Fact]
    public void ResolveUploadPath_RemoteDirectory_AppendsFileName()
    {
        Assert.Equal(
            "/archive/report.pdf",
            VaultPathResolver.ResolveUploadPath("/documents", "report.pdf", "/archive/"));
    }

    [Fact]
    public void ResolveUploadPath_RemoteFile_IsUsedAsIs()
    {
        Assert.Equal(
            "/archive/renamed.pdf",
            VaultPathResolver.ResolveUploadPath("/documents", "report.pdf", "/archive/renamed.pdf"));
    }

    [Fact]
    public void ResolveDownloadPath_MissingLocalPath_UsesRemoteFileName()
    {
        Assert.Equal(
            "report.pdf",
            VaultPathResolver.ResolveDownloadPath("/documents/report.pdf", null));
    }
}
