using Microsoft.EntityFrameworkCore.Migrations;

namespace TransactionProcessing.ConfigurationService.Hosting.Migrations;

public sealed partial class RemoveLayerAssignmentOrder : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Transfer the established service-layer order to the layer before removing the
        // per-assignment order column. This is a one-time data migration only.
        migrationBuilder.Sql(
            """
            ;WITH ServiceLayerOrder AS
            (
                SELECT layer.Id,
                    CONVERT(int, ROW_NUMBER() OVER (
                        PARTITION BY layer.ServiceId, layer.EnvironmentName
                        ORDER BY assignment.[Order], layer.Name) - 1) AS SortOrder
                FROM dbo.Layers AS layer
                INNER JOIN dbo.LayerAssignments AS assignment ON assignment.LayerId = layer.Id
                WHERE layer.Scope = N'Service'
            )
            UPDATE layer
            SET SortOrder = ordered.SortOrder
            FROM dbo.Layers AS layer
            INNER JOIN ServiceLayerOrder AS ordered ON ordered.Id = layer.Id;
            """);

        migrationBuilder.Sql(
            """
            ;WITH InstanceLayerOrder AS
            (
                SELECT layer.Id,
                    CONVERT(int, ROW_NUMBER() OVER (
                        ORDER BY MIN(assignment.[Order]), layer.Name) - 1) AS SortOrder
                FROM dbo.Layers AS layer
                INNER JOIN dbo.LayerAssignments AS assignment ON assignment.LayerId = layer.Id
                WHERE layer.Scope = N'Instance'
                GROUP BY layer.Id, layer.Name
            )
            UPDATE layer
            SET SortOrder = ordered.SortOrder
            FROM dbo.Layers AS layer
            INNER JOIN InstanceLayerOrder AS ordered ON ordered.Id = layer.Id;
            """);

        migrationBuilder.DropIndex(
            name: "IX_LayerAssignments_ServiceId_EnvironmentName_Order",
            table: "LayerAssignments");

        migrationBuilder.DropColumn(
            name: "Order",
            table: "LayerAssignments");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "Order",
            table: "LayerAssignments",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.Sql(
            """
            ;WITH AssignmentOrder AS
            (
                SELECT assignment.ServiceId, assignment.EnvironmentName, assignment.LayerId,
                    CONVERT(int, ROW_NUMBER() OVER (
                        PARTITION BY assignment.ServiceId, assignment.EnvironmentName
                        ORDER BY CASE layer.Scope WHEN N'Shared' THEN 0 WHEN N'Instance' THEN 1 ELSE 2 END,
                            layer.SortOrder, layer.Name) - 1) AS OrderValue
                FROM dbo.LayerAssignments AS assignment
                INNER JOIN dbo.Layers AS layer ON layer.Id = assignment.LayerId
            )
            UPDATE assignment
            SET [Order] = ordered.OrderValue
            FROM dbo.LayerAssignments AS assignment
            INNER JOIN AssignmentOrder AS ordered
                ON ordered.ServiceId = assignment.ServiceId
                AND ordered.EnvironmentName = assignment.EnvironmentName
                AND ordered.LayerId = assignment.LayerId;
            """);

        migrationBuilder.CreateIndex(
            name: "IX_LayerAssignments_ServiceId_EnvironmentName_Order",
            table: "LayerAssignments",
            columns: new[] { "ServiceId", "EnvironmentName", "Order" },
            unique: true);
    }
}
