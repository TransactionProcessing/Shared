using System.Reflection;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using TransactionProcessing.Shared.IntegrationTesting.TestContainers;
using TransactionProcessing.Shared.Logger;

namespace TransactionProcessing.Shared.IntegrationTesting.UnitTests;

public class DockerResourceOwnershipTests
{
    public class ResourceProxy : DispatchProxy
    {
        public List<string> Events { get; set; } = [];
        public string Name { get; set; } = "";
        public string? FailOnce { get; set; }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            string operation = method!.Name;
            this.Events.Add($"{this.Name}:{operation}");
            if (operation == this.FailOnce)
            {
                this.FailOnce = null;
                throw new InvalidOperationException($"{this.Name} failed");
            }

            return operation switch
            {
                "StopAsync" or "DeleteAsync" => Task.CompletedTask,
                "DisposeAsync" => ValueTask.CompletedTask,
                _ => throw new NotSupportedException(operation)
            };
        }
    }

    private static T Resource<T>(string name, List<string> events, string? failOnce = null) where T : class
    {
        T resource = DispatchProxy.Create<T, ResourceProxy>();
        ResourceProxy proxy = (ResourceProxy)(object)resource;
        proxy.Name = name;
        proxy.Events = events;
        proxy.FailOnce = failOnce;
        return resource;
    }

    private static SqlServerTestRunFixture Fixture(IContainer container, INetwork network) =>
        (SqlServerTestRunFixture)Activator.CreateInstance(
            typeof(SqlServerTestRunFixture), BindingFlags.Instance | BindingFlags.NonPublic,
            null, ["run", DateTimeOffset.Now, "sql", container, network], null)!;

    private sealed class Helper : DockerHelper
    {
        public Helper() => this.Logger = NullLogger.Instance;
        public List<string> Events { get; } = [];
        public bool FailStartup { get; init; }
        public string? Failure { get; init; }
        public string? NetworkFailure { get; init; }
        public string? CertificateDirectory => this.IntegrationTestCertificate?.CertificateDirectory;
        public IContainer? Borrowed { get; private set; }

        protected override void SetHostTraceFolder(string scenarioName, DateTimeOffset? runStartedAt = null) { }
        public override Task<INetwork> SetupTestNetwork(string? networkName = null, bool reuseIfExists = false) =>
            Task.FromResult(Resource<INetwork>("network", this.Events, this.NetworkFailure));
        protected override Task LoadEventStoreProjections(CancellationToken cancellationToken) => Task.CompletedTask;
        public override Task CreateSubscriptions(CancellationToken cancellationToken) => Task.CompletedTask;

        protected override Task OnScenarioStarted(string scenarioName, DockerServices services, CancellationToken cancellationToken)
        {
            if (this.FailStartup)
            {
                this.RegisterContainer(DockerServices.SqlServer, Resource<IContainer>("first", this.Events), DockerResourceOwnership.Owned);
                this.RegisterContainer(DockerServices.KurrentDb, Resource<IContainer>("second", this.Events, this.Failure), DockerResourceOwnership.Owned);
                throw new InvalidOperationException("startup failed");
            }
            return Task.CompletedTask;
        }

        public void AddBorrowed()
        {
            this.Borrowed = Resource<IContainer>("borrowed", this.Events);
            this.RegisterContainer(DockerServices.SqlServer, this.Borrowed, DockerResourceOwnership.Borrowed);
        }

        public void ReleaseBorrowed() => this.ReleaseBorrowedContainer(this.Borrowed!);

        public void AddRetained() => this.RegisterContainer(
            DockerServices.SecurityService, Resource<IContainer>("retained", this.Events), DockerResourceOwnership.Owned);

        public void AddExtension() => this.RegisterContainer(
            DockerServices.None, Resource<IContainer>("extension", this.Events), DockerResourceOwnership.Owned);
    }

    [Fact]
    public async Task Extension_is_cleaned_up_even_when_services_are_shared()
    {
        Helper helper = new();
        await helper.StartContainersForScenarioRun("test", DockerServices.None, CancellationToken.None);
        helper.AddExtension();
        await helper.StopContainersForScenarioRun(DockerServices.SqlServer);
        await helper.StopContainersForScenarioRun(DockerServices.None);
        Assert.Equal(["extension:StopAsync", "extension:DisposeAsync", "network:DeleteAsync", "network:DisposeAsync"], helper.Events);
    }

    [Theory]
    [InlineData("DeleteAsync")]
    [InlineData("DisposeAsync")]
    public async Task Failed_network_cleanup_can_be_retried(string failure)
    {
        Helper helper = new() { NetworkFailure = failure };
        await helper.StartContainersForScenarioRun("test", DockerServices.None, CancellationToken.None);
        await Assert.ThrowsAsync<AggregateException>(() => helper.StopContainersForScenarioRun(DockerServices.None));
        Assert.NotNull(helper.CertificateDirectory);

        await helper.StopContainersForScenarioRun(DockerServices.None);
        Assert.Null(helper.CertificateDirectory);
        Assert.Equal(failure == "DeleteAsync" ? 2 : 1, helper.Events.Count(e => e == "network:DeleteAsync"));
    }

    [Fact]
    public async Task Shared_service_retains_its_network_and_certificate_until_final_stop()
    {
        Helper helper = new();
        await helper.StartContainersForScenarioRun("test", DockerServices.None, CancellationToken.None);
        helper.AddRetained();
        await helper.StopContainersForScenarioRun(DockerServices.SecurityService);
        Assert.Empty(helper.Events);
        Assert.NotNull(helper.CertificateDirectory);

        await helper.StopContainersForScenarioRun(DockerServices.None);
        Assert.Equal(["retained:StopAsync", "retained:DisposeAsync", "network:DeleteAsync", "network:DisposeAsync"], helper.Events);
        Assert.Null(helper.CertificateDirectory);
    }

    [Theory]
    [InlineData("StopAsync")]
    [InlineData("DisposeAsync")]
    public async Task Startup_failure_preserves_errors_and_retries_only_remaining_resources(string failure)
    {
        Helper helper = new() { FailStartup = true, Failure = failure };
        AggregateException error = await Assert.ThrowsAsync<AggregateException>(() =>
            helper.StartContainersForScenarioRun("test", DockerServices.None, CancellationToken.None));

        Assert.Equal("startup failed", error.InnerExceptions[0].Message);
        Assert.IsType<AggregateException>(error.InnerExceptions[1]);
        Assert.Contains("first:DisposeAsync", helper.Events);
        Assert.DoesNotContain("network:DeleteAsync", helper.Events);
        Assert.NotNull(helper.CertificateDirectory);
        Assert.True(Directory.Exists(helper.CertificateDirectory));

        await helper.StopContainersForScenarioRun(DockerServices.None);
        await helper.StopContainersForScenarioRun(DockerServices.None);
        Assert.Null(helper.CertificateDirectory);
        Assert.Equal(1, helper.Events.Count(e => e == "first:DisposeAsync"));
        Assert.Equal(failure == "StopAsync" ? 2 : 1, helper.Events.Count(e => e == "second:StopAsync"));
        Assert.Equal(1, helper.Events.Count(e => e == "network:DeleteAsync"));
    }

    [Fact]
    public async Task Borrowed_resources_are_retained_until_released()
    {
        Helper helper = new();
        await helper.StartContainersForScenarioRun("test", DockerServices.None, CancellationToken.None);
        helper.AddBorrowed();
        await helper.StopContainersForScenarioRun(DockerServices.None);
        Assert.Empty(helper.Events);
        Assert.NotNull(helper.CertificateDirectory);
        Assert.Throws<InvalidOperationException>(helper.DisposeIntegrationTestCertificate);

        helper.ReleaseBorrowed();
        await helper.StopContainersForScenarioRun(DockerServices.None);
        Assert.DoesNotContain(helper.Events, e => e.StartsWith("borrowed:"));
        Assert.Contains("network:DeleteAsync", helper.Events);
        Assert.Null(helper.CertificateDirectory);
    }

    [Fact]
    public async Task Shared_sql_fixture_is_owned_by_its_caller()
    {
        List<string> events = [];
        IContainer container = Resource<IContainer>("sql", events);
        INetwork network = Resource<INetwork>("shared network", events);
        SqlServerTestRunFixture fixture = Fixture(container, network);
        Helper helper = new();
        helper.UseSharedSqlServer(fixture);
        await helper.StartContainersForScenarioRun("test", DockerServices.SqlServer, CancellationToken.None);
        await helper.StopContainersForScenarioRun(DockerServices.None);
        Assert.Empty(events);

        await fixture.DisposeAsync();
        await fixture.DisposeAsync();
        Assert.Equal(["sql:DisposeAsync", "shared network:DeleteAsync", "shared network:DisposeAsync"], events);
    }

    [Theory]
    [InlineData("container")]
    [InlineData("network")]
    public async Task Shared_sql_fixture_retries_failed_cleanup(string failure)
    {
        List<string> events = [];
        IContainer container = Resource<IContainer>("sql", events, failure == "container" ? "DisposeAsync" : null);
        INetwork network = Resource<INetwork>("network", events, failure == "network" ? "DisposeAsync" : null);
        SqlServerTestRunFixture fixture = Fixture(container, network);

        await Assert.ThrowsAsync<AggregateException>(() => fixture.DisposeAsync().AsTask());
        await fixture.DisposeAsync();
        await fixture.DisposeAsync();
        Assert.Equal(failure == "container" ? 2 : 1, events.Count(e => e == "sql:DisposeAsync"));
        Assert.Equal(1, events.Count(e => e == "network:DeleteAsync"));
        Assert.Equal(failure == "network" ? 2 : 1, events.Count(e => e == "network:DisposeAsync"));
    }
}
