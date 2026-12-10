using Microsoft.EntityFrameworkCore;

namespace TransactionProcessing.ConfigurationService.Hosting;

public static class ConfigurationDatabaseMigrator
{
    public const string HistoryTable = "__ConfigurationServiceMigrationsHistory";
    public const string BaselineMigration = "20261208202026_InitialConfigurationSchema";
    public const string SortOrderMigration = "20261208213000_EnsureLayerSortOrder";

    public static async Task MigrateAsync(ConfigurationServiceDbContext database, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        if (!await database.Database.CanConnectAsync(cancellationToken))
        {
            await database.Database.MigrateAsync(cancellationToken);
            return;
        }

        await BaselineExistingDatabaseAsync(database, cancellationToken);
        await database.Database.MigrateAsync(cancellationToken);
    }

    private static async Task BaselineExistingDatabaseAsync(ConfigurationServiceDbContext database, CancellationToken cancellationToken)
    {
        if (!database.Database.IsSqlServer()) return;

        string productVersion = typeof(DbContext).Assembly.GetName().Version is { } version
            ? $"{version.Major}.{version.Minor}.{version.Build}"
            : "11.0.0";

        await database.Database.ExecuteSqlAsync($"""
            DECLARE @HasLegacySchema bit = CASE WHEN
                OBJECT_ID(N'dbo.Services', N'U') IS NOT NULL AND
                OBJECT_ID(N'dbo.Layers', N'U') IS NOT NULL AND
                OBJECT_ID(N'dbo.LayerAssignments', N'U') IS NOT NULL AND
                OBJECT_ID(N'dbo.PublishedConfigurations', N'U') IS NOT NULL AND
                OBJECT_ID(N'dbo.Revisions', N'U') IS NOT NULL AND
                OBJECT_ID(N'dbo.ApiKeys', N'U') IS NOT NULL AND
                OBJECT_ID(N'dbo.OperatorAccounts', N'U') IS NOT NULL AND
                OBJECT_ID(N'dbo.AuditEntries', N'U') IS NOT NULL AND
                OBJECT_ID(N'dbo.SeedImports', N'U') IS NOT NULL
                THEN 1 ELSE 0 END;
            DECLARE @HasSortOrder bit = CASE WHEN COL_LENGTH(N'dbo.Layers', N'SortOrder') IS NULL THEN 0 ELSE 1 END;

            IF @HasLegacySchema = 1
            BEGIN
                IF OBJECT_ID(N'dbo.__ConfigurationServiceMigrationsHistory', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.__ConfigurationServiceMigrationsHistory
                    (
                        MigrationId nvarchar(150) NOT NULL CONSTRAINT PK_ConfigurationServiceMigrationsHistory PRIMARY KEY,
                        ProductVersion nvarchar(32) NOT NULL
                    );
                END;

                IF NOT EXISTS (SELECT 1 FROM dbo.__ConfigurationServiceMigrationsHistory)
                BEGIN
                    INSERT INTO dbo.__ConfigurationServiceMigrationsHistory (MigrationId, ProductVersion)
                    VALUES ({BaselineMigration}, {productVersion});
                END;

                IF @HasSortOrder = 1
                    AND EXISTS (SELECT 1 FROM dbo.__ConfigurationServiceMigrationsHistory WHERE MigrationId = {BaselineMigration})
                    AND NOT EXISTS (SELECT 1 FROM dbo.__ConfigurationServiceMigrationsHistory WHERE MigrationId = {SortOrderMigration})
                BEGIN
                    INSERT INTO dbo.__ConfigurationServiceMigrationsHistory (MigrationId, ProductVersion)
                    VALUES ({SortOrderMigration}, {productVersion});
                END;
            END;
            """, cancellationToken);
    }
}
