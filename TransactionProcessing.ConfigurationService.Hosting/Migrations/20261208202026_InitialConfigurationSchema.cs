using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TransactionProcessing.ConfigurationService.Hosting.Migrations;

/// <inheritdoc />
public partial class _20261208202026_InitialConfigurationSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ApiKeys",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ServiceId = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                EnvironmentName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                Hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RevokedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ApiKeys", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "AuditEntries",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Actor = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                Action = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                Target = table.Column<string>(type: "nvarchar(240)", maxLength: 240, nullable: false),
                ChangeNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AuditEntries", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Layers",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                Scope = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                ServiceId = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                EnvironmentName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                JsonDocument = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Enabled = table.Column<bool>(type: "bit", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Layers", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "OperatorAccounts",
            columns: table => new
            {
                Username = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                PasswordSalt = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                PasswordHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OperatorAccounts", x => x.Username);
            });

        migrationBuilder.CreateTable(
            name: "PublishedConfigurations",
            columns: table => new
            {
                ServiceId = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                EnvironmentName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                Revision = table.Column<int>(type: "int", nullable: false),
                ETag = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                JsonDocument = table.Column<string>(type: "nvarchar(max)", nullable: false),
                PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PublishedConfigurations", x => new { x.ServiceId, x.EnvironmentName });
            });

        migrationBuilder.CreateTable(
            name: "Revisions",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                ServiceId = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                EnvironmentName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                Revision = table.Column<int>(type: "int", nullable: false),
                JsonDocument = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Actor = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                ChangeNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Revisions", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "SeedImports",
            columns: table => new
            {
                SeedId = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                Actor = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                ImportedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SeedImports", x => x.SeedId);
            });

        migrationBuilder.CreateTable(
            name: "Services",
            columns: table => new
            {
                ServiceId = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                DisplayName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Enabled = table.Column<bool>(type: "bit", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Services", x => x.ServiceId);
            });

        migrationBuilder.CreateTable(
            name: "LayerAssignments",
            columns: table => new
            {
                ServiceId = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                EnvironmentName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                LayerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Order = table.Column<int>(type: "int", nullable: false),
                Enabled = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LayerAssignments", x => new { x.ServiceId, x.EnvironmentName, x.LayerId });
                table.ForeignKey(
                    name: "FK_LayerAssignments_Layers_LayerId",
                    column: x => x.LayerId,
                    principalTable: "Layers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ApiKeys_Hash",
            table: "ApiKeys",
            column: "Hash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_LayerAssignments_LayerId",
            table: "LayerAssignments",
            column: "LayerId");

        migrationBuilder.CreateIndex(
            name: "IX_LayerAssignments_ServiceId_EnvironmentName_Order",
            table: "LayerAssignments",
            columns: new[] { "ServiceId", "EnvironmentName", "Order" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Layers_Scope_ServiceId_EnvironmentName_Name",
            table: "Layers",
            columns: new[] { "Scope", "ServiceId", "EnvironmentName", "Name" },
            unique: true,
            filter: "[ServiceId] IS NOT NULL AND [EnvironmentName] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Revisions_ServiceId_EnvironmentName_Revision",
            table: "Revisions",
            columns: new[] { "ServiceId", "EnvironmentName", "Revision" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ApiKeys");

        migrationBuilder.DropTable(
            name: "AuditEntries");

        migrationBuilder.DropTable(
            name: "LayerAssignments");

        migrationBuilder.DropTable(
            name: "OperatorAccounts");

        migrationBuilder.DropTable(
            name: "PublishedConfigurations");

        migrationBuilder.DropTable(
            name: "Revisions");

        migrationBuilder.DropTable(
            name: "SeedImports");

        migrationBuilder.DropTable(
            name: "Services");

        migrationBuilder.DropTable(
            name: "Layers");
    }
}
