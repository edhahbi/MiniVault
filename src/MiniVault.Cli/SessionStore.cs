using System.Text.Json;

namespace MiniVault.Cli;

/// <summary>A persisted Coordinator session.</summary>
public sealed record Session(string Server, string AccessToken, DateTimeOffset ExpiresAt, string Username);

/// <summary>Stores the session under <c>~/.minivault/session.json</c> by default.</summary>
public sealed class SessionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    public SessionStore(string? filePath = null)
    {
        if (!string.IsNullOrWhiteSpace(filePath))
        {
            FilePath = filePath;
            return;
        }

        var custom = Environment.GetEnvironmentVariable("MINIVAULT_SESSION");
        FilePath = !string.IsNullOrWhiteSpace(custom)
            ? custom
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".minivault",
                "session.json");
    }

    public string FilePath { get; }

    public Session? Load()
    {
        if (!File.Exists(FilePath))
        {
            return null;
        }

        try
        {
            using var stream = File.OpenRead(FilePath);
            return JsonSerializer.Deserialize<Session>(stream, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    public void Save(Session session)
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporaryPath = FilePath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(session, JsonOptions));
        File.Move(temporaryPath, FilePath, overwrite: true);

        if (!OperatingSystem.IsWindows())
        {
            try
            {
                File.SetUnixFileMode(
                    FilePath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            catch (PlatformNotSupportedException)
            {
                // The platform does not expose Unix permissions; the token is still user-scoped.
            }
        }
    }

    public void Clear()
    {
        if (File.Exists(FilePath))
        {
            File.Delete(FilePath);
        }
    }
}
