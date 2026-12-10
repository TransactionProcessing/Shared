using Microsoft.EntityFrameworkCore.Migrations;

namespace TransactionProcessing.ConfigurationService.Hosting.Migrations;

public sealed partial class EnsureLayerSortOrder : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "SortOrder",
            table: "Layers",
            type: "int",
            nullable: false,
            defaultValue: 0);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Some upgraded databases already had this column before the migration was baselined.
        // Keep it on rollback so reverting never removes ordering data that predates the history row.
    }
}
