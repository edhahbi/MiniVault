using MiniVault.Cli;

namespace MiniVault.UnitTests.CliTests;

public sealed class ShellCommandTests
{
    private static readonly string[] PutArguments = ["report.pdf", "/documents/report.pdf"];
    private static readonly string[] QuotedArguments =
        ["annual report.pdf", "/documents/annual report.pdf"];
    private static readonly string[] DirectoryArguments = ["/my documents"];
    private static readonly string[] RootArguments = ["/"];

    [Fact]
    public void Parse_SplitsCommandAndArguments()
    {
        var command = ShellCommand.Parse("put report.pdf /documents/report.pdf");

        Assert.Equal("put", command.Name);
        Assert.Equal(PutArguments, command.Arguments);
    }

    [Fact]
    public void Parse_DoubleQuotes_KeepSpaces()
    {
        var command = ShellCommand.Parse("put \"annual report.pdf\" \"/documents/annual report.pdf\"");

        Assert.Equal(QuotedArguments, command.Arguments);
    }

    [Fact]
    public void Parse_SingleQuotes_KeepSpaces()
    {
        var command = ShellCommand.Parse("mkdir '/my documents'");

        Assert.Equal(DirectoryArguments, command.Arguments);
    }

    [Fact]
    public void Parse_BackslashEscapes_SpecialCharacters()
    {
        var command = ShellCommand.Parse("mkdir /my\\ documents");

        Assert.Equal(DirectoryArguments, command.Arguments);
    }

    [Fact]
    public void Parse_CommandName_IsLowercase()
    {
        var command = ShellCommand.Parse("LS /");

        Assert.Equal("ls", command.Name);
        Assert.Equal(RootArguments, command.Arguments);
    }

    [Fact]
    public void Parse_EmptyLine_Throws()
    {
        Assert.Throws<CliException>(() => ShellCommand.Parse("   "));
    }

    [Fact]
    public void Parse_UnterminatedQuote_Throws()
    {
        Assert.Throws<CliException>(() => ShellCommand.Parse("put \"report.pdf"));
    }
}
