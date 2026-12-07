using Microsoft.EntityFrameworkCore;
using MiniVault.Coordinator.Application.Common;
using MiniVault.Coordinator.Domain.Files;
using MiniVault.Coordinator.Infrastructure.Persistence;

namespace MiniVault.Coordinator.Application.Directories;

/// <summary>Builds virtual paths for every directory owned by a user.</summary>
public sealed class DirectoryPaths
{
    private readonly Dictionary<Guid, string> paths;

    private DirectoryPaths(Dictionary<Guid, string> paths) => this.paths = paths;

    public static async Task<DirectoryPaths> LoadAsync(
        CoordinatorDbContext db,
        Guid ownerId,
        CancellationToken cancellationToken)
    {
        var directories = await db.DirectoryEntries
            .Where(d => d.OwnerId == ownerId)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var byId = directories.ToDictionary(d => d.Id);
        var resolved = new Dictionary<Guid, string>();

        string Resolve(Guid id)
        {
            if (resolved.TryGetValue(id, out var existing))
            {
                return existing;
            }

            if (!byId.TryGetValue(id, out var directory))
            {
                return VaultPath.Root;
            }

            string path;
            if (directory.ParentDirectoryId is not { } parentId || !byId.ContainsKey(parentId))
            {
                path = VaultPath.Root;
            }
            else
            {
                var parentPath = Resolve(parentId);
                path = parentPath == VaultPath.Root
                    ? "/" + directory.Name
                    : parentPath + "/" + directory.Name;
            }

            resolved[id] = path;
            return path;
        }

        foreach (var directory in directories)
        {
            Resolve(directory.Id);
        }

        return new DirectoryPaths(resolved);
    }

    public string ForDirectory(Guid directoryId) =>
        paths.TryGetValue(directoryId, out var path) ? path : VaultPath.Root;

    public string ForFile(FileEntry file) =>
        ForDirectory(file.ParentDirectoryId) == VaultPath.Root
            ? "/" + file.Name
            : ForDirectory(file.ParentDirectoryId) + "/" + file.Name;
}
