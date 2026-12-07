namespace MiniVault.Coordinator.Application.Common;

/// <summary>Normalizes and validates virtual vault paths.</summary>
public static class VaultPath
{
    public const string Root = "/";
    public const int MaxPathLength = 1024;
    public const int MaxSegmentLength = 255;

    public static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Root;
        }

        var value = path.Trim().Replace('\\', '/');
        if (!value.StartsWith('/'))
        {
            value = "/" + value;
        }

        if (value.Length > MaxPathLength)
        {
            throw new ArgumentException($"Path exceeds {MaxPathLength} characters.", nameof(path));
        }

        var segments = value.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var segment in segments)
        {
            ValidateSegment(segment);
        }

        return segments.Length == 0 ? Root : "/" + string.Join('/', segments);
    }

    public static (string ParentPath, string Name) SplitParent(string path)
    {
        var normalized = Normalize(path);
        if (normalized == Root)
        {
            throw new ArgumentException("The root path has no parent.", nameof(path));
        }

        var index = normalized.LastIndexOf('/');
        var parent = index <= 0 ? Root : normalized[..index];
        var name = normalized[(index + 1)..];
        return (parent, name);
    }

    public static string Combine(string parentPath, string name)
    {
        var parent = Normalize(parentPath);
        ValidateSegment(name);
        return parent == Root ? "/" + name : parent + "/" + name;
    }

    public static IReadOnlyList<string> Segments(string path) =>
        Normalize(path).Split('/', StringSplitOptions.RemoveEmptyEntries);

    public static void ValidateSegment(string segment)
    {
        if (string.IsNullOrWhiteSpace(segment))
        {
            throw new ArgumentException("Path segment cannot be empty.", nameof(segment));
        }

        if (segment.Length > MaxSegmentLength)
        {
            throw new ArgumentException($"Path segment exceeds {MaxSegmentLength} characters.", nameof(segment));
        }

        if (segment is "." or "..")
        {
            throw new ArgumentException("Path traversal segments are not allowed.", nameof(segment));
        }

        if (segment.Any(char.IsControl))
        {
            throw new ArgumentException("Path segment contains control characters.", nameof(segment));
        }

        if (segment.Contains('/') || segment.Contains('\\'))
        {
            throw new ArgumentException("Path segment cannot contain separators.", nameof(segment));
        }
    }
}
