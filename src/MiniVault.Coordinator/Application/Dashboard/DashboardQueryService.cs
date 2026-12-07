using Microsoft.EntityFrameworkCore;
using MiniVault.Coordinator.Application.Dashboard;
using MiniVault.Coordinator.Application.Directories;
using MiniVault.Coordinator.Infrastructure.Persistence;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Application.Dashboard;

public sealed class DashboardQueryService(IDbContextFactory<CoordinatorDbContext> dbFactory)
{
    public async Task<IReadOnlyList<DashboardFile>> GetFilesAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var files = await db.Files
            .AsNoTracking()
            .Include(f => f.Blocks)
                .ThenInclude(b => b.Replicas)
                    .ThenInclude(r => r.StorageNode)
            .AsSplitQuery()
            .OrderByDescending(f => f.CreatedAt)
            .ToListAsync(cancellationToken);

        var owners = await db.Users
            .AsNoTracking()
            .ToDictionaryAsync(u => u.Id, u => u.Username, cancellationToken);

        var pathsByOwner = new Dictionary<Guid, DirectoryPaths>();
        foreach (var ownerId in files.Select(f => f.OwnerId).Distinct())
        {
            pathsByOwner[ownerId] = await DirectoryPaths.LoadAsync(db, ownerId, cancellationToken);
        }

        return files
            .Select(file =>
            {
                var blocks = file.Blocks
                    .OrderBy(b => b.Index)
                    .Select(b => new DashboardBlock(
                        b.Id,
                        b.Index,
                        b.Size,
                        b.Checksum,
                        b.Replicas
                            .OrderBy(r => r.StorageNodeId)
                            .Select(r => new DashboardReplica(
                                r.StorageNodeId,
                                r.StorageNode?.Host ?? "unknown",
                                r.StorageNode?.TcpPort ?? 0,
                                r.State,
                                r.StorageNode?.Status ?? NodeStatus.Offline))
                            .ToArray()))
                    .ToArray();

                var healthyReplicas = file.Blocks
                    .SelectMany(b => b.Replicas)
                    .Count(r => r.State == ReplicaState.Healthy && r.StorageNode?.Status == NodeStatus.Healthy);

                var path = pathsByOwner.TryGetValue(file.OwnerId, out var paths)
                    ? paths.ForFile(file)
                    : file.Name;

                return new DashboardFile(
                    file.Id,
                    owners.GetValueOrDefault(file.OwnerId, "unknown"),
                    path,
                    file.Name,
                    file.Size,
                    file.ContentHash,
                    file.Status,
                    file.CreatedAt,
                    file.Blocks.Count,
                    healthyReplicas,
                    blocks);
            })
            .ToArray();
    }
}
