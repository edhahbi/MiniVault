using Microsoft.EntityFrameworkCore;

using MiniVault.Coordinator.Domain.Files;
using MiniVault.Coordinator.Domain.Nodes;
using MiniVault.Coordinator.Domain.Users;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Infrastructure.Persistence;

public sealed class CoordinatorDbContext(DbContextOptions<CoordinatorDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<DirectoryEntry> DirectoryEntries => Set<DirectoryEntry>();

    public DbSet<FileEntry> Files => Set<FileEntry>();

    public DbSet<Block> Blocks => Set<Block>();

    public DbSet<BlockReplica> BlockReplicas => Set<BlockReplica>();

    public DbSet<StorageNode> StorageNodes => Set<StorageNode>();

    public DbSet<UploadOperation> UploadOperations => Set<UploadOperation>();

    public DbSet<RepairOperation> RepairOperations => Set<RepairOperation>();

    public DbSet<PendingDeletion> PendingDeletions => Set<PendingDeletion>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(u => u.Id);
            entity.Property(u => u.Username).HasMaxLength(32).IsRequired();
            entity.Property(u => u.NormalizedUsername).HasMaxLength(32).IsRequired();
            entity.Property(u => u.PasswordHash).HasMaxLength(512).IsRequired();
            entity.HasIndex(u => u.NormalizedUsername).IsUnique();
        });

        modelBuilder.Entity<DirectoryEntry>(entity =>
        {
            entity.HasKey(d => d.Id);
            entity.Property(d => d.Name).HasMaxLength(255).IsRequired();
            entity.HasIndex(d => new { d.OwnerId, d.ParentDirectoryId, d.Name }).IsUnique();

            // Plain unique indexes treat NULL parents as distinct, so the root needs its own index.
            entity.HasIndex(d => d.OwnerId)
                .IsUnique()
                .HasFilter("\"ParentDirectoryId\" IS NULL")
                .HasDatabaseName("IX_DirectoryEntries_OwnerId_Root");
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(d => d.OwnerId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(d => d.Parent)
                .WithMany(d => d.Children)
                .HasForeignKey(d => d.ParentDirectoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FileEntry>(entity =>
        {
            entity.HasKey(f => f.Id);
            entity.Property(f => f.Name).HasMaxLength(255).IsRequired();
            entity.Property(f => f.ContentHash).HasMaxLength(64);
            entity.Property(f => f.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(f => f.Version).IsRowVersion();
            entity.HasIndex(f => new { f.OwnerId, f.ParentDirectoryId, f.Name }).IsUnique();
            entity.HasIndex(f => new { f.Status, f.CreatedAt });
            entity.ToTable(table => table.HasCheckConstraint("CK_Files_Status", StatusCheck<FileStatus>("Status")));
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(f => f.OwnerId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(f => f.Parent)
                .WithMany(d => d.Files)
                .HasForeignKey(f => f.ParentDirectoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Block>(entity =>
        {
            entity.HasKey(b => b.Id);
            entity.Property(b => b.Checksum).HasMaxLength(64);
            entity.HasIndex(b => new { b.FileId, b.Index }).IsUnique();
            entity.HasOne(b => b.File)
                .WithMany(f => f.Blocks)
                .HasForeignKey(b => b.FileId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BlockReplica>(entity =>
        {
            entity.HasKey(r => new { r.BlockId, r.StorageNodeId });
            entity.Property(r => r.State).HasConversion<string>().HasMaxLength(32);
            entity.ToTable(table => table.HasCheckConstraint("CK_BlockReplicas_State", StatusCheck<ReplicaState>("State")));
            entity.HasOne(r => r.Block)
                .WithMany(b => b.Replicas)
                .HasForeignKey(r => r.BlockId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(r => r.StorageNode)
                .WithMany(n => n.Replicas)
                .HasForeignKey(r => r.StorageNodeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StorageNode>(entity =>
        {
            entity.HasKey(n => n.Id);
            entity.Property(n => n.Host).HasMaxLength(255).IsRequired();
            entity.Property(n => n.Status).HasConversion<string>().HasMaxLength(32);

            // The monitor decides from LastHeartbeatAt; if a heartbeat lands in between, its save fails.
            entity.Property(n => n.LastHeartbeatAt).IsConcurrencyToken();
            entity.ToTable(table => table.HasCheckConstraint("CK_StorageNodes_Status", StatusCheck<NodeStatus>("Status")));
            entity.Ignore(n => n.AvailableBytes);
            entity.Ignore(n => n.Utilization);
        });

        modelBuilder.Entity<UploadOperation>(entity =>
        {
            entity.HasKey(u => u.Id);
            entity.Property(u => u.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(u => u.Error).HasMaxLength(1024);
            entity.Property(u => u.IdempotencyKey).HasMaxLength(128);
            entity.Property(u => u.RequestHash).HasMaxLength(64);
            entity.HasIndex(u => u.FileId);
            entity.HasIndex(u => new { u.Status, u.CreatedAt });
            entity.HasIndex(u => new { u.OwnerId, u.IdempotencyKey })
                .IsUnique()
                .HasFilter("\"IdempotencyKey\" IS NOT NULL");
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(u => u.OwnerId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.ToTable(table => table.HasCheckConstraint("CK_UploadOperations_Status", StatusCheck<UploadStatus>("Status")));
            entity.HasOne(u => u.File)
                .WithOne(f => f.Upload)
                .HasForeignKey<UploadOperation>(u => u.FileId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RepairOperation>(entity =>
        {
            entity.HasKey(r => r.Id);
            entity.Property(r => r.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(r => r.Error).HasMaxLength(1024);
            entity.HasIndex(r => new { r.BlockId, r.Status });
            entity.ToTable(table => table.HasCheckConstraint("CK_RepairOperations_Status", StatusCheck<RepairStatus>("Status")));
            entity.HasOne(r => r.Block)
                .WithMany()
                .HasForeignKey(r => r.BlockId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(r => r.SourceNode)
                .WithMany()
                .HasForeignKey(r => r.SourceNodeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(r => r.DestinationNode)
                .WithMany()
                .HasForeignKey(r => r.DestinationNodeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PendingDeletion>(entity =>
        {
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Error).HasMaxLength(1024);
            entity.HasIndex(p => p.StorageNodeId);
            entity.HasIndex(p => new { p.BlockId, p.StorageNodeId }).IsUnique();
            entity.HasOne(p => p.StorageNode)
                .WithMany()
                .HasForeignKey(p => p.StorageNodeId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    /// <summary>A check constraint limiting a string-mapped enum column to the enum's names.</summary>
    private static string StatusCheck<TEnum>(string column)
        where TEnum : struct, Enum =>
        $"\"{column}\" IN ({string.Join(", ", Enum.GetNames<TEnum>().Select(name => $"'{name}'"))})";
}