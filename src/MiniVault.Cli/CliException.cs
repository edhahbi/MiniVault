namespace MiniVault.Cli;

/// <summary>An expected command failure that should be printed without a stack trace.</summary>
public sealed class CliException(string message) : Exception(message);
