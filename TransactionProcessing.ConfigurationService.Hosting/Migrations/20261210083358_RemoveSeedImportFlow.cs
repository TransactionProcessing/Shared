using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TransactionProcessing.ConfigurationService.Hosting.Migrations;

/// <inheritdoc />
public partial class RemoveSeedImportFlow : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SeedImports");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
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
    }
}
