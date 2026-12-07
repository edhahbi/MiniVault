namespace MiniVault.Cli;

/// <summary>Resolves user-supplied vault paths against the shell's working directory.</summary>
public static class VaultPathResolver
{
    public const string Root = "/";

    public static string Resolve(string workingDirectory, string? path)
    {
        var baseDirectory = Normalize(workingDirectory);
        if (string.IsNullOrWhiteSpace(path))
        {
            return baseDirectory;
        }

        var value = path.Trim().Replace('\\', '/');
        return value.StartsWith('/')
            ? Normalize(value)
            : Normalize(baseDirectory + "/" + value);
    }

    public static string ResolveUploadPath(
        string workingDirectory,
        string localFileName,
        string? remotePath)
    {
        if (string.IsNullOrWhiteSpace(remotePath))
        {
            return Resolve(workingDirectory, localFileName);
        }

        return remotePath.EndsWith('/')
            ? Resolve(workingDirectory, remotePath + localFileName)
            : Resolve(workingDirectory, remotePath);
    }

    public static string ResolveDownloadPath(string remotePath, string? localPath)
    {
        var fileName = Split(remotePath).LastOrDefault() ?? "download.bin";
        if (string.IsNullOrWhiteSpace(localPath))
        {
            return fileName;
        }

        return localPath.EndsWith('/') || Directory.Exists(localPath)
            ? Path.Combine(localPath, fileName)
            : localPath;
    }

    private static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Root;
        }

        var segments = new List<string>();
        foreach (var segment in Split(path.Replace('\\', '/')))
        {
            switch (segment)
            {
                case ".":
                    break;
                case "..":
                    if (segments.Count > 0)
                    {
                        segments.RemoveAt(segments.Count - 1);
                    }

                    break;
                default:
                    segments.Add(segment);
                    break;
            }
        }

        return segments.Count == 0 ? Root : "/" + string.Join('/', segments);
    }

    private static string[] Split(string path) =>
        path.Split('/', StringSplitOptions.RemoveEmptyEntries);
}
