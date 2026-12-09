using MiniVault.StorageNode.Blocks;

namespace MiniVault.UnitTests.StorageNode;

/// <summary>
/// An in-memory filesystem that models what survives a power loss: file content survives only
/// after <see cref="FlushFile"/>, and a directory entry (create, rename, delete) survives only
/// after <see cref="SyncDirectory"/> on its directory. <see cref="PowerLoss"/> discards
/// everything else, as a kernel crash or power cut would on ext4 or xfs.
/// </summary>
/// <remarks>Paths are Unix-style and absolute; the tests run on Linux.</remarks>
internal sealed class SimulatedPowerLossFileSystem : IBlockFileSystem
{
    private readonly Lock gate = new();
    private readonly Node root = Node.NewDirectory();

    public SimulatedPowerLossFileSystem() => root.DurableChildren = [];

    /// <summary>Called before each operation with its name and path; may throw to inject a fault.</summary>
    public Action<string, string>? OnOperation { get; set; }

    public long AvailableFreeSpace { get; set; } = 1L << 40;

    /// <summary>Drops every change that was not flushed or synced.</summary>
    public void PowerLoss()
    {
        lock (gate)
        {
            Restore(root);
        }
    }

    public bool DirectoryExists(string path)
    {
        lock (gate)
        {
            return Find(path) is { IsDirectory: true };
        }
    }

    public void CreateDirectory(string path)
    {
        lock (gate)
        {
            var node = root;
            foreach (var part in Split(path))
            {
                if (!node.Children.TryGetValue(part, out var next))
                {
                    next = Node.NewDirectory();
                    node.Children[part] = next;
                }

                node = next.IsDirectory ? next : throw new IOException($"'{part}' is a file.");
            }
        }
    }

    public IEnumerable<string> EnumerateFiles(string directory, string searchPattern, bool recursive)
    {
        var suffix = searchPattern.TrimStart('*');
        lock (gate)
        {
            var start = Find(directory) ?? throw new DirectoryNotFoundException(directory);
            List<string> results = [];
            Collect(start, directory.TrimEnd('/'), suffix, recursive, results);
            return results;
        }
    }

    public bool FileExists(string path)
    {
        lock (gate)
        {
            return Find(path) is { IsDirectory: false };
        }
    }

    public long GetFileLength(string path)
    {
        lock (gate)
        {
            return RequireFile(path).Content.Length;
        }
    }

    public Task<byte[]?> ReadFileOrNullAsync(string path, CancellationToken cancellationToken)
    {
        OnOperation?.Invoke("read", path);
        lock (gate)
        {
            return Task.FromResult(Find(path) is { IsDirectory: false } file ? file.Content.ToArray() : null);
        }
    }

    public Task WriteFileAsync(string path, ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        OnOperation?.Invoke("write", path);
        lock (gate)
        {
            var (parent, name) = RequireParent(path);
            if (!parent.Children.TryGetValue(name, out var file))
            {
                file = Node.NewFile();
                parent.Children[name] = file;
            }

            file.Content = data.ToArray();
        }

        return Task.CompletedTask;
    }

    public void FlushFile(string path)
    {
        OnOperation?.Invoke("flush", path);
        lock (gate)
        {
            var file = RequireFile(path);
            file.DurableContent = file.Content.ToArray();
        }
    }

    public void MoveFile(string sourcePath, string destinationPath)
    {
        OnOperation?.Invoke("move", sourcePath);
        lock (gate)
        {
            var (sourceParent, sourceName) = RequireParent(sourcePath);
            if (!sourceParent.Children.TryGetValue(sourceName, out var file) || file.IsDirectory)
            {
                throw new FileNotFoundException(sourcePath);
            }

            var (destinationParent, destinationName) = RequireParent(destinationPath);
            if (destinationParent.Children.ContainsKey(destinationName))
            {
                throw new IOException($"'{destinationPath}' already exists.");
            }

            sourceParent.Children.Remove(sourceName);
            destinationParent.Children[destinationName] = file;
        }
    }

    public void DeleteFile(string path)
    {
        OnOperation?.Invoke("delete", path);
        lock (gate)
        {
            if (Find(Path.GetDirectoryName(path)!) is { IsDirectory: true } parent)
            {
                parent.Children.Remove(Path.GetFileName(path));
            }
        }
    }

    public void SyncDirectory(string path)
    {
        OnOperation?.Invoke("syncdir", path);
        lock (gate)
        {
            var directory = Find(path) is { IsDirectory: true } found
                ? found
                : throw new DirectoryNotFoundException(path);
            directory.DurableChildren = new Dictionary<string, Node>(directory.Children);
        }
    }

    public long GetAvailableFreeSpace(string path) => AvailableFreeSpace;

    private static string[] Split(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);

    private static void Restore(Node directory)
    {
        directory.Children = new Dictionary<string, Node>(directory.DurableChildren ?? []);
        foreach (var child in directory.Children.Values)
        {
            if (child.IsDirectory)
            {
                Restore(child);
            }
            else
            {
                child.Content = child.DurableContent.ToArray();
            }
        }
    }

    private static void Collect(Node directory, string path, string suffix, bool recursive, List<string> results)
    {
        foreach (var (name, child) in directory.Children)
        {
            var childPath = $"{path}/{name}";
            if (!child.IsDirectory && name.EndsWith(suffix, StringComparison.Ordinal))
            {
                results.Add(childPath);
            }
            else if (child.IsDirectory && recursive)
            {
                Collect(child, childPath, suffix, recursive, results);
            }
        }
    }

    private Node? Find(string path)
    {
        var node = root;
        foreach (var part in Split(path))
        {
            if (!node.IsDirectory || !node.Children.TryGetValue(part, out var next))
            {
                return null;
            }

            node = next;
        }

        return node;
    }

    private Node RequireFile(string path) =>
        Find(path) is { IsDirectory: false } file ? file : throw new FileNotFoundException(path);

    private (Node Parent, string Name) RequireParent(string path)
    {
        var parent = Find(Path.GetDirectoryName(path)!);
        return parent is { IsDirectory: true }
            ? (parent, Path.GetFileName(path))
            : throw new DirectoryNotFoundException(path);
    }

    private sealed class Node
    {
        public bool IsDirectory { get; private init; }

        public Dictionary<string, Node> Children { get; set; } = [];

        /// <summary>Entries as of the last directory sync; <see langword="null"/> means never synced.</summary>
        public Dictionary<string, Node>? DurableChildren { get; set; }

        public byte[] Content { get; set; } = [];

        /// <summary>Content as of the last flush; a new file has none.</summary>
        public byte[] DurableContent { get; set; } = [];

        public static Node NewDirectory() => new() { IsDirectory = true };

        public static Node NewFile() => new() { IsDirectory = false };
    }
}