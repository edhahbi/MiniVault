namespace MiniVault.Cli;

/// <summary>A persisted Coordinator session.</summary>
public sealed record Session(
    string Server,
    string AccessToken,
    DateTimeOffset ExpiresAt,
    string Username);
