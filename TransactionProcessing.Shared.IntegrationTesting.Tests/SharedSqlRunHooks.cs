using Reqnroll;
using TransactionProcessing.Shared.IntegrationTesting.TestContainers;

namespace TransactionProcessing.Shared.IntegrationTesting.Tests;

[Binding]
public class SharedSqlRunHooks
{
    public static SqlServerTestRunFixture? Sql { get; private set; }

    [BeforeTestRun]
    public static async Task StartSql()
    {
        Sql = await SqlServerTestRunFixture.StartAsync().ConfigureAwait(false);
    }

    [AfterTestRun]
    public static async Task StopSql()
    {
        if (Sql is not null)
        {
            await Sql.DisposeAsync().ConfigureAwait(false);
            Sql = null;
        }
    }
}
