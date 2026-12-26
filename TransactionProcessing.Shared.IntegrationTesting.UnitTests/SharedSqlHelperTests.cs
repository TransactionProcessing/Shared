using System.Reflection;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using Microsoft.Data.SqlClient;
using TransactionProcessing.Shared.IntegrationTesting;
using TransactionProcessing.Shared.IntegrationTesting.Docker;
using TransactionProcessing.Shared.IntegrationTesting.TestContainers;
using Xunit;

namespace TransactionProcessing.Shared.IntegrationTesting.UnitTests;

public class SharedSqlHelperTests
{
    private sealed class Helper(SqlServerTestRunFixture? fixture) : NewDockerHelper(fixture)
    {
        public string ConnectionString(string name) => this.SetConnectionString(name);
        public string Rewrite(string sql) => this.RewriteSeedDatabaseNames(sql);
    }

    private static SqlServerTestRunFixture CreateFixture()
    {
        IContainer container = DispatchProxy.Create<IContainer, NewDockerHelperReviewTests.ResourceProxy>();
        INetwork network = DispatchProxy.Create<INetwork, NewDockerHelperReviewTests.ResourceProxy>();
        return new SqlServerTestRunFixture("run", DateTimeOffset.Now, "shared-sql", container, network);
    }

    private static Helper CreateHelper(SqlServerTestRunFixture? fixture)
    {
        Helper helper = new(fixture) { TestId = Guid.NewGuid(), RequiredDockerServices = DockerServices.SqlServer };
        helper.SetupContainerNames();
        return helper;
    }

    [Fact]
    public void Shared_sql_uses_fixture_hostname_and_isolates_database_names()
    {
        SqlServerTestRunFixture fixture = CreateFixture();
        Helper first = CreateHelper(fixture);
        Helper second = CreateHelper(fixture);
        SqlConnectionStringBuilder firstConnection = new(first.ConnectionString("ReadModel"));
        SqlConnectionStringBuilder secondConnection = new(second.ConnectionString("ReadModel"));

        Assert.Equal("shared-sql,1433", firstConnection.DataSource);
        Assert.Equal($"ReadModel-{first.TestId}", firstConnection.InitialCatalog);
        Assert.NotEqual(firstConnection.InitialCatalog, secondConnection.InitialCatalog);
        Assert.Equal(firstConnection.InitialCatalog, new SqlConnectionStringBuilder(first.ConnectionString(firstConnection.InitialCatalog)).InitialCatalog);
        Assert.Equal("master", new SqlConnectionStringBuilder(first.ConnectionString("master")).InitialCatalog);
    }

    [Fact]
    public void Seed_names_match_direct_connection_strings_and_leave_master_unchanged()
    {
        Helper helper = CreateHelper(CreateFixture());
        string rewritten = helper.Rewrite("server=localhost;database=ReadModel;Encrypt=false; database=master;");
        string database = new SqlConnectionStringBuilder(helper.ConnectionString("ReadModel")).InitialCatalog;
        Assert.Contains($"database={database};", rewritten);
        Assert.Contains("database=master;", rewritten);
    }

    [Fact]
    public void Without_fixture_names_remain_isolated_by_container()
    {
        Helper helper = CreateHelper(null);
        SqlConnectionStringBuilder connection = new(helper.ConnectionString("ReadModel"));
        Assert.Equal($"sqlserver{helper.TestId:N},1433", connection.DataSource);
        Assert.Equal("ReadModel", connection.InitialCatalog);
        Assert.Equal("database=ReadModel;", helper.Rewrite("database=ReadModel;"));
    }
}
