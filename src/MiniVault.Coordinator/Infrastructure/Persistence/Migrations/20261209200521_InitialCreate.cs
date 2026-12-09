using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MiniVault.Coordinator.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261209200521_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "StorageNodes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Host = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                TcpPort = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                LastHeartbeatAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CapacityBytes = table.Column<long>(type: "bigint", nullable: false),
                UsedBytes = table.Column<long>(type: "bigint", nullable: false),
                BlockCount = table.Column<int>(type: "integer", nullable: false),
                RegisteredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StorageNodes", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Users",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Username = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                NormalizedUsername = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                PasswordHash = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                IsAdmin = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Users", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "PendingDeletions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                BlockId = table.Column<Guid>(type: "uuid", nullable: false),
                StorageNodeId = table.Column<Guid>(type: "uuid", nullable: false),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                LastAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Error = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PendingDeletions", x => x.Id);
                table.ForeignKey(
                    name: "FK_PendingDeletions_StorageNodes_StorageNodeId",
                    column: x => x.StorageNodeId,
                    principalTable: "StorageNodes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DirectoryEntries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                ParentDirectoryId = table.Column<Guid>(type: "uuid", nullable: true),
                Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DirectoryEntries", x => x.Id);
                table.ForeignKey(
                    name: "FK_DirectoryEntries_DirectoryEntries_ParentDirectoryId",
                    column: x => x.ParentDirectoryId,
                    principalTable: "DirectoryEntries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DirectoryEntries_Users_OwnerId",
                    column: x => x.OwnerId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Files",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                ParentDirectoryId = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                Size = table.Column<long>(type: "bigint", nullable: false),
                ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Files", x => x.Id);
                table.ForeignKey(
                    name: "FK_Files_DirectoryEntries_ParentDirectoryId",
                    column: x => x.ParentDirectoryId,
                    principalTable: "DirectoryEntries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Files_Users_OwnerId",
                    column: x => x.OwnerId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Blocks",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                FileId = table.Column<Guid>(type: "uuid", nullable: false),
                Index = table.Column<int>(type: "integer", nullable: false),
                Size = table.Column<int>(type: "integer", nullable: false),
                Checksum = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Blocks", x => x.Id);
                table.ForeignKey(
                    name: "FK_Blocks_Files_FileId",
                    column: x => x.FileId,
                    principalTable: "Files",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "UploadOperations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                FileId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Error = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UploadOperations", x => x.Id);
                table.ForeignKey(
                    name: "FK_UploadOperations_Files_FileId",
                    column: x => x.FileId,
                    principalTable: "Files",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "BlockReplicas",
            columns: table => new
            {
                BlockId = table.Column<Guid>(type: "uuid", nullable: false),
                StorageNodeId = table.Column<Guid>(type: "uuid", nullable: false),
                State = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                VerifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BlockReplicas", x => new { x.BlockId, x.StorageNodeId });
                table.ForeignKey(
                    name: "FK_BlockReplicas_Blocks_BlockId",
                    column: x => x.BlockId,
                    principalTable: "Blocks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_BlockReplicas_StorageNodes_StorageNodeId",
                    column: x => x.StorageNodeId,
                    principalTable: "StorageNodes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "RepairOperations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                BlockId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceNodeId = table.Column<Guid>(type: "uuid", nullable: false),
                DestinationNodeId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Error = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RepairOperations", x => x.Id);
                table.ForeignKey(
                    name: "FK_RepairOperations_Blocks_BlockId",
                    column: x => x.BlockId,
                    principalTable: "Blocks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_RepairOperations_StorageNodes_DestinationNodeId",
                    column: x => x.DestinationNodeId,
                    principalTable: "StorageNodes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RepairOperations_StorageNodes_SourceNodeId",
                    column: x => x.SourceNodeId,
                    principalTable: "StorageNodes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_BlockReplicas_StorageNodeId",
            table: "BlockReplicas",
            column: "StorageNodeId");

        migrationBuilder.CreateIndex(
            name: "IX_Blocks_FileId_Index",
            table: "Blocks",
            columns: new[] { "FileId", "Index" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DirectoryEntries_OwnerId_ParentDirectoryId_Name",
            table: "DirectoryEntries",
            columns: new[] { "OwnerId", "ParentDirectoryId", "Name" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DirectoryEntries_ParentDirectoryId",
            table: "DirectoryEntries",
            column: "ParentDirectoryId");

        migrationBuilder.CreateIndex(
            name: "IX_Files_OwnerId_ParentDirectoryId_Name",
            table: "Files",
            columns: new[] { "OwnerId", "ParentDirectoryId", "Name" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Files_ParentDirectoryId",
            table: "Files",
            column: "ParentDirectoryId");

        migrationBuilder.CreateIndex(
            name: "IX_PendingDeletions_BlockId",
            table: "PendingDeletions",
            column: "BlockId");

        migrationBuilder.CreateIndex(
            name: "IX_PendingDeletions_StorageNodeId",
            table: "PendingDeletions",
            column: "StorageNodeId");

        migrationBuilder.CreateIndex(
            name: "IX_RepairOperations_BlockId_Status",
            table: "RepairOperations",
            columns: new[] { "BlockId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_RepairOperations_DestinationNodeId",
            table: "RepairOperations",
            column: "DestinationNodeId");

        migrationBuilder.CreateIndex(
            name: "IX_RepairOperations_SourceNodeId",
            table: "RepairOperations",
            column: "SourceNodeId");

        migrationBuilder.CreateIndex(
            name: "IX_UploadOperations_FileId",
            table: "UploadOperations",
            column: "FileId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Users_NormalizedUsername",
            table: "Users",
            column: "NormalizedUsername",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "BlockReplicas");

        migrationBuilder.DropTable(
            name: "PendingDeletions");

        migrationBuilder.DropTable(
            name: "RepairOperations");

        migrationBuilder.DropTable(
            name: "UploadOperations");

        migrationBuilder.DropTable(
            name: "Blocks");

        migrationBuilder.DropTable(
            name: "StorageNodes");

        migrationBuilder.DropTable(
            name: "Files");

        migrationBuilder.DropTable(
            name: "DirectoryEntries");

        migrationBuilder.DropTable(
            name: "Users");
    }
}