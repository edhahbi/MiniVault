using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MiniVault.Coordinator.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261209200739_MetadataConstraints : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_PendingDeletions_BlockId",
            table: "PendingDeletions");

        migrationBuilder.AddColumn<string>(
            name: "IdempotencyKey",
            table: "UploadOperations",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "OwnerId",
            table: "UploadOperations",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        // Existing uploads take the owner of their file, before the foreign key is added.
        migrationBuilder.Sql(
            """
            UPDATE "UploadOperations" AS u
            SET "OwnerId" = f."OwnerId"
            FROM "Files" AS f
            WHERE f."Id" = u."FileId";
            """);

        // Keep the oldest of any duplicate pending deletions before the unique index.
        migrationBuilder.Sql(
            """
            DELETE FROM "PendingDeletions" AS p
            USING "PendingDeletions" AS older
            WHERE p."BlockId" = older."BlockId"
              AND p."StorageNodeId" = older."StorageNodeId"
              AND (p."CreatedAt", p."Id") > (older."CreatedAt", older."Id");
            """);

        migrationBuilder.AddColumn<string>(
            name: "RequestHash",
            table: "UploadOperations",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        // Files."xmin" is PostgreSQL's system row version, present on every table; nothing to add.

        migrationBuilder.CreateIndex(
            name: "IX_UploadOperations_OwnerId_IdempotencyKey",
            table: "UploadOperations",
            columns: new[] { "OwnerId", "IdempotencyKey" },
            unique: true,
            filter: "\"IdempotencyKey\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_UploadOperations_Status_CreatedAt",
            table: "UploadOperations",
            columns: new[] { "Status", "CreatedAt" });

        migrationBuilder.AddCheckConstraint(
            name: "CK_UploadOperations_Status",
            table: "UploadOperations",
            sql: "\"Status\" IN ('Pending', 'Committing', 'Completed', 'Failed')");

        migrationBuilder.AddCheckConstraint(
            name: "CK_StorageNodes_Status",
            table: "StorageNodes",
            sql: "\"Status\" IN ('Healthy', 'Suspect', 'Offline', 'Draining')");

        migrationBuilder.AddCheckConstraint(
            name: "CK_RepairOperations_Status",
            table: "RepairOperations",
            sql: "\"Status\" IN ('Pending', 'Copying', 'Completed', 'Failed')");

        migrationBuilder.CreateIndex(
            name: "IX_PendingDeletions_BlockId_StorageNodeId",
            table: "PendingDeletions",
            columns: new[] { "BlockId", "StorageNodeId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Files_Status_CreatedAt",
            table: "Files",
            columns: new[] { "Status", "CreatedAt" });

        migrationBuilder.AddCheckConstraint(
            name: "CK_Files_Status",
            table: "Files",
            sql: "\"Status\" IN ('Uploading', 'Available', 'Deleting', 'Failed')");

        migrationBuilder.CreateIndex(
            name: "IX_DirectoryEntries_OwnerId_Root",
            table: "DirectoryEntries",
            column: "OwnerId",
            unique: true,
            filter: "\"ParentDirectoryId\" IS NULL");

        migrationBuilder.AddCheckConstraint(
            name: "CK_BlockReplicas_State",
            table: "BlockReplicas",
            sql: "\"State\" IN ('Healthy', 'Suspected', 'Missing', 'Copying')");

        migrationBuilder.AddForeignKey(
            name: "FK_UploadOperations_Users_OwnerId",
            table: "UploadOperations",
            column: "OwnerId",
            principalTable: "Users",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_UploadOperations_Users_OwnerId",
            table: "UploadOperations");

        migrationBuilder.DropIndex(
            name: "IX_UploadOperations_OwnerId_IdempotencyKey",
            table: "UploadOperations");

        migrationBuilder.DropIndex(
            name: "IX_UploadOperations_Status_CreatedAt",
            table: "UploadOperations");

        migrationBuilder.DropCheckConstraint(
            name: "CK_UploadOperations_Status",
            table: "UploadOperations");

        migrationBuilder.DropCheckConstraint(
            name: "CK_StorageNodes_Status",
            table: "StorageNodes");

        migrationBuilder.DropCheckConstraint(
            name: "CK_RepairOperations_Status",
            table: "RepairOperations");

        migrationBuilder.DropIndex(
            name: "IX_PendingDeletions_BlockId_StorageNodeId",
            table: "PendingDeletions");

        migrationBuilder.DropIndex(
            name: "IX_Files_Status_CreatedAt",
            table: "Files");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Files_Status",
            table: "Files");

        migrationBuilder.DropIndex(
            name: "IX_DirectoryEntries_OwnerId_Root",
            table: "DirectoryEntries");

        migrationBuilder.DropCheckConstraint(
            name: "CK_BlockReplicas_State",
            table: "BlockReplicas");

        migrationBuilder.DropColumn(
            name: "IdempotencyKey",
            table: "UploadOperations");

        migrationBuilder.DropColumn(
            name: "OwnerId",
            table: "UploadOperations");

        migrationBuilder.DropColumn(
            name: "RequestHash",
            table: "UploadOperations");

        migrationBuilder.CreateIndex(
            name: "IX_PendingDeletions_BlockId",
            table: "PendingDeletions",
            column: "BlockId");
    }
}