using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using MiniVault.Coordinator.Domain.Files;
using MiniVault.Coordinator.Domain.Nodes;
using MiniVault.Coordinator.Domain.Users;
using MiniVault.Coordinator.Infrastructure.Persistence;
using MiniVault.Protocol.Contracts;
using MiniVault.TestSupport;

using Npgsql;

using CoordinatorNode = MiniVault.Coordinator.Domain.Nodes.StorageNode;

namespace MiniVault.IntegrationTests.Persistence;

/// <summary>Milestone 04: schema, constraints and concurrency on a real PostgreSQL server.</summary>
public sealed class MetadataStoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migrate_EmptyDatabase_AppliesEveryMigrationAndMatchesTheModel()
    {
        var factory = PostgresTestServer.CreateFactory(await PostgresTestServer.CreateDatabaseAsync(Token));
        await using var db = await factory.CreateDbContextAsync(Token);

        await db.Database.MigrateAsync(Token);

        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Token));
        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync(Token));
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Migrate_FromPreviousSchema_KeepsDataAndBackfillsNewColumns()
    {
        var factory = PostgresTestServer.CreateFactory(await PostgresTestServer.CreateDatabaseAsync(Token));
        await using var db = await factory.CreateDbContextAsync(Token);
        var migrator = db.GetService<IMigrator>();
        var previous = db.Database.GetMigrations().Single(id => id.EndsWith("_InitialCreate", StringComparison.Ordinal));
        await migrator.MigrateAsync(previous, Token);

        // Rows written by the previous version, including two copies of one pending deletion,
        // which the new unique index forbids.
        var (userId, rootId, fileId, uploadId, nodeId, blockId) =
            (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "Users" ("Id", "Username", "NormalizedUsername", "PasswordHash", "IsAdmin", "CreatedAt")
            VALUES ({userId}, 'alice', 'ALICE', 'hash', FALSE, {Now});
            INSERT INTO "DirectoryEntries" ("Id", "OwnerId", "ParentDirectoryId", "Name", "CreatedAt")
            VALUES ({rootId}, {userId}, NULL, '', {Now});
            INSERT INTO "Files" ("Id", "OwnerId", "ParentDirectoryId", "Name", "Size", "ContentHash", "Status", "CreatedAt", "UpdatedAt")
            VALUES ({fileId}, {userId}, {rootId}, 'a.bin', 10, NULL, 'Uploading', {Now}, {Now});
            INSERT INTO "UploadOperations" ("Id", "FileId", "Status", "CreatedAt")
            VALUES ({uploadId}, {fileId}, 'Pending', {Now});
            INSERT INTO "StorageNodes" ("Id", "Host", "TcpPort", "Status", "LastHeartbeatAt", "CapacityBytes", "UsedBytes", "BlockCount", "RegisteredAt")
            VALUES ({nodeId}, 'node1', 7001, 'Healthy', {Now}, 100, 0, 0, {Now});
            INSERT INTO "PendingDeletions" ("Id", "BlockId", "StorageNodeId", "Attempts", "CreatedAt")
            VALUES ({Guid.NewGuid()}, {blockId}, {nodeId}, 1, {Now}),
                   ({Guid.NewGuid()}, {blockId}, {nodeId}, 1, {Now.AddMinutes(1)});
            """,
            Token);

        await migrator.MigrateAsync(cancellationToken: Token);

        db.ChangeTracker.Clear();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Token));
        var upload = await db.UploadOperations.AsNoTracking().SingleAsync(u => u.Id == uploadId, Token);
        Assert.Equal(userId, upload.OwnerId);
        Assert.Null(upload.IdempotencyKey);
        Assert.Equal(FileStatus.Uploading, (await db.Files.AsNoTracking().SingleAsync(f => f.Id == fileId, Token)).Status);
        var deletion = await db.PendingDeletions.AsNoTracking().SingleAsync(Token);
        Assert.Equal(Now, deletion.CreatedAt);
    }

    [Fact]
    public async Task SaveReplica_SameBlockAndNodeFromTwoContextsConcurrently_StoresOneRow()
    {
        var factory = await PostgresTestServer.CreateMigratedDatabaseAsync(Token);
        var seed = await SeedAsync(factory);

        var attempts = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => TryAddReplicaAsync(factory, seed.BlockId, seed.SecondNodeId)));

        Assert.Equal(1, attempts.Count(succeeded => succeeded));
        await using var db = await factory.CreateDbContextAsync(Token);
        Assert.Equal(1, await db.BlockReplicas.CountAsync(r => r.BlockId == seed.BlockId && r.StorageNodeId == seed.SecondNodeId, Token));
    }

    [Fact]
    public async Task SaveDirectory_SecondRootForOwner_IsRejected()
    {
        var factory = await PostgresTestServer.CreateMigratedDatabaseAsync(Token);
        var seed = await SeedAsync(factory);
        await using var db = await factory.CreateDbContextAsync(Token);
        db.DirectoryEntries.Add(new DirectoryEntry { OwnerId = seed.UserId, ParentDirectoryId = null, Name = "other", CreatedAt = Now });

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Token));

        Assert.True(DbErrors.IsUniqueViolation(exception, "IX_DirectoryEntries_OwnerId_Root"));
    }

    [Fact]
    public async Task SavePendingDeletion_DuplicateBlockAndNode_IsRejected()
    {
        var factory = await PostgresTestServer.CreateMigratedDatabaseAsync(Token);
        var seed = await SeedAsync(factory);
        await using var db = await factory.CreateDbContextAsync(Token);
        db.PendingDeletions.Add(new PendingDeletion { BlockId = seed.BlockId, StorageNodeId = seed.NodeId, CreatedAt = Now });
        await db.SaveChangesAsync(Token);
        db.PendingDeletions.Add(new PendingDeletion { BlockId = seed.BlockId, StorageNodeId = seed.NodeId, CreatedAt = Now });

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Token));

        Assert.True(DbErrors.IsUniqueViolation(exception, "IX_PendingDeletions_BlockId_StorageNodeId"));
    }

    [Fact]
    public async Task SaveUpload_IdempotencyKeyReusedBySameOwner_IsRejectedButOtherOwnersMayUseIt()
    {
        var factory = await PostgresTestServer.CreateMigratedDatabaseAsync(Token);
        var first = await SeedAsync(factory);
        var second = await SeedAsync(factory);
        await using var db = await factory.CreateDbContextAsync(Token);
        await db.UploadOperations.Where(u => u.Id == first.UploadId || u.Id == second.UploadId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(u => u.IdempotencyKey, "key-1"), Token);
        var otherFile = new FileEntry { OwnerId = first.UserId, ParentDirectoryId = first.RootId, Name = "b.bin", CreatedAt = Now, UpdatedAt = Now };
        db.Files.Add(otherFile);
        db.UploadOperations.Add(new UploadOperation { FileId = otherFile.Id, OwnerId = first.UserId, IdempotencyKey = "key-1", CreatedAt = Now });

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Token));

        Assert.True(DbErrors.IsUniqueViolation(exception, "IX_UploadOperations_OwnerId_IdempotencyKey"));
    }

    [Theory]
    [InlineData("""UPDATE "Files" SET "Status" = 'Bogus'""")]
    [InlineData("""UPDATE "UploadOperations" SET "Status" = 'Bogus'""")]
    [InlineData("""UPDATE "BlockReplicas" SET "State" = 'Bogus'""")]
    [InlineData("""UPDATE "StorageNodes" SET "Status" = 'Bogus'""")]
    [InlineData("""UPDATE "RepairOperations" SET "Status" = 'Bogus'""")]
    public async Task UpdateStatus_ValueOutsideTheStateMachine_IsRejectedByCheckConstraint(string update)
    {
        var factory = await PostgresTestServer.CreateMigratedDatabaseAsync(Token);
        await SeedAsync(factory);
        await using var db = await factory.CreateDbContextAsync(Token);

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => db.Database.ExecuteSqlRawAsync(update, Token));

        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
    }

    [Fact]
    public async Task SaveFile_ChangedByAnotherContextSinceRead_FailsWithConcurrencyConflict()
    {
        // The commit-versus-delete race: both read the file while it is Uploading.
        var factory = await PostgresTestServer.CreateMigratedDatabaseAsync(Token);
        var seed = await SeedAsync(factory);
        await using var committing = await factory.CreateDbContextAsync(Token);
        await using var deleting = await factory.CreateDbContextAsync(Token);
        var toCommit = await committing.Files.SingleAsync(f => f.Id == seed.FileId, Token);
        var toDelete = await deleting.Files.SingleAsync(f => f.Id == seed.FileId, Token);

        toDelete.MarkDeleting(Now);
        await deleting.SaveChangesAsync(Token);
        toCommit.MarkAvailable(new string('a', 64), Now);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => committing.SaveChangesAsync(Token));
        await using var check = await factory.CreateDbContextAsync(Token);
        Assert.Equal(FileStatus.Deleting, (await check.Files.SingleAsync(f => f.Id == seed.FileId, Token)).Status);
    }

    [Fact]
    public async Task SaveNode_MonitorDecisionAfterAConcurrentHeartbeat_FailsWithConcurrencyConflict()
    {
        var factory = await PostgresTestServer.CreateMigratedDatabaseAsync(Token);
        var seed = await SeedAsync(factory);
        await using var monitor = await factory.CreateDbContextAsync(Token);
        await using var heartbeat = await factory.CreateDbContextAsync(Token);
        var monitored = await monitor.StorageNodes.SingleAsync(n => n.Id == seed.NodeId, Token);
        var beating = await heartbeat.StorageNodes.SingleAsync(n => n.Id == seed.NodeId, Token);

        beating.ApplyHeartbeat("node1", 7001, 1000, 0, 0, Now.AddSeconds(30));
        await heartbeat.SaveChangesAsync(Token);
        monitored.MarkSuspect();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => monitor.SaveChangesAsync(Token));
        await using var check = await factory.CreateDbContextAsync(Token);
        Assert.Equal(NodeStatus.Healthy, (await check.StorageNodes.SingleAsync(n => n.Id == seed.NodeId, Token)).Status);
    }

    [Fact]
    public async Task SaveNode_UsageIncrementDuringHeartbeat_DoesNotConflict()
    {
        // Repair counts a copy with an atomic increment, which must not collide with heartbeats.
        var factory = await PostgresTestServer.CreateMigratedDatabaseAsync(Token);
        var seed = await SeedAsync(factory);
        await using var heartbeat = await factory.CreateDbContextAsync(Token);
        var beating = await heartbeat.StorageNodes.SingleAsync(n => n.Id == seed.NodeId, Token);
        await using var repair = await factory.CreateDbContextAsync(Token);

        await repair.StorageNodes.Where(n => n.Id == seed.NodeId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(n => n.UsedBytes, n => n.UsedBytes + 10), Token);
        beating.ApplyHeartbeat("node1", 7001, 1000, 500, 1, Now.AddSeconds(30));
        await heartbeat.SaveChangesAsync(Token);

        await using var check = await factory.CreateDbContextAsync(Token);
        Assert.Equal(500, (await check.StorageNodes.SingleAsync(n => n.Id == seed.NodeId, Token)).UsedBytes);
    }

    private static async Task<bool> TryAddReplicaAsync(IDbContextFactory<CoordinatorDbContext> factory, Guid blockId, Guid nodeId)
    {
        await using var db = await factory.CreateDbContextAsync(Token);
        db.BlockReplicas.Add(new BlockReplica { BlockId = blockId, StorageNodeId = nodeId });
        try
        {
            await db.SaveChangesAsync(Token);
            return true;
        }
        catch (DbUpdateException exception) when (DbErrors.IsUniqueViolation(exception, "PK_BlockReplicas"))
        {
            return false;
        }
    }

    private sealed record Seed(Guid UserId, Guid RootId, Guid FileId, Guid UploadId, Guid BlockId, Guid NodeId, Guid SecondNodeId);

    /// <summary>A user with a root directory, an uploading file with one block on one node, and a repair.</summary>
    private static async Task<Seed> SeedAsync(IDbContextFactory<CoordinatorDbContext> factory)
    {
        await using var db = await factory.CreateDbContextAsync(Token);
        var user = new User { Username = $"u{Guid.NewGuid():N}"[..20], PasswordHash = "hash", CreatedAt = Now };
        user.NormalizedUsername = user.Username.ToUpperInvariant();
        var root = new DirectoryEntry { OwnerId = user.Id, Name = string.Empty, CreatedAt = Now };
        var node = new CoordinatorNode { Host = "node1", TcpPort = 7001, CapacityBytes = 1000, LastHeartbeatAt = Now, RegisteredAt = Now };
        var secondNode = new CoordinatorNode { Host = "node2", TcpPort = 7001, CapacityBytes = 1000, LastHeartbeatAt = Now, RegisteredAt = Now };
        var file = new FileEntry { OwnerId = user.Id, ParentDirectoryId = root.Id, Name = "a.bin", Size = 10, CreatedAt = Now, UpdatedAt = Now };
        var upload = new UploadOperation { FileId = file.Id, OwnerId = user.Id, CreatedAt = Now };
        var block = new Block { FileId = file.Id, Index = 0, Size = 10, CreatedAt = Now };
        block.Replicas.Add(new BlockReplica { BlockId = block.Id, StorageNodeId = node.Id });
        file.Blocks.Add(block);
        var repair = new RepairOperation { BlockId = block.Id, SourceNodeId = node.Id, DestinationNodeId = secondNode.Id, CreatedAt = Now };

        db.AddRange(user, root, node, secondNode, file, upload, repair);
        await db.SaveChangesAsync(Token);
        return new Seed(user.Id, root.Id, file.Id, upload.Id, block.Id, node.Id, secondNode.Id);
    }
}