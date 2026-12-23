using System.Reflection;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using TransactionProcessing.Shared.IntegrationTesting;
using TransactionProcessing.Shared.IntegrationTesting.Docker;
using TransactionProcessing.UnionResults;
using Xunit;

namespace TransactionProcessing.Shared.IntegrationTesting.UnitTests;

public class NewDockerHelperReviewTests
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
                throw new InvalidOperationException("cleanup failed");
            }
            return operation switch
            {
                "StopAsync" or "DeleteAsync" => Task.CompletedTask,
                "DisposeAsync" => ValueTask.CompletedTask,
                "GetMappedPublicPort" => (ushort)12345,
                _ => throw new NotSupportedException(operation)
            };
        }
    }

    private sealed class Helper : NewDockerHelper
    {
        public List<string> Events { get; } = [];
        public int SubscriptionAttempts { get; private set; }

        public void AddResources(string? failure = null)
        {
            IContainer container = DispatchProxy.Create<IContainer, ResourceProxy>();
            ResourceProxy proxy = (ResourceProxy)(object)container;
            proxy.Events = this.Events;
            proxy.Name = "container";
            proxy.FailOnce = failure;
            this.Containers.Add((DockerServices.SqlServer, container));
            INetwork network = DispatchProxy.Create<INetwork, ResourceProxy>();
            proxy = (ResourceProxy)(object)network;
            proxy.Events = this.Events;
            proxy.Name = "network";
            this.TestNetworks.Add(network);
        }

        protected override Task<Result> CreateSubscription(EndpointDefinition endpointDefinition, string indexName, string tag, CancellationToken cancellationToken)
        {
            this.SubscriptionAttempts++;
            return Task.FromResult<Result>(Results.Fail("subscription unavailable"));
        }
    }

    [Theory]
    [InlineData("StopAsync")]
    [InlineData("DisposeAsync")]
    public async Task Cleanup_retries_failed_container_before_removing_network(string failure)
    {
        Helper helper = new();
        helper.AddResources(failure);
        await Assert.ThrowsAsync<AggregateException>(() => helper.StopContainersForScenarioRun(DockerServices.None));
        Assert.DoesNotContain("network:DeleteAsync", helper.Events);
        await helper.StopContainersForScenarioRun(DockerServices.None);
        await helper.StopContainersForScenarioRun(DockerServices.None);
        Assert.Equal(failure == "StopAsync" ? 2 : 1, helper.Events.Count(x => x == "container:StopAsync"));
        Assert.Equal(1, helper.Events.Count(x => x == "network:DeleteAsync"));
    }

    [Fact]
    public async Task Shared_container_keeps_network_until_final_cleanup()
    {
        Helper helper = new();
        helper.AddResources();
        await helper.StopContainersForScenarioRun(DockerServices.SqlServer);
        Assert.Empty(helper.Events);
        await helper.StopContainersForScenarioRun(DockerServices.None);
        Assert.Equal(["container:StopAsync", "container:DisposeAsync", "network:DeleteAsync", "network:DisposeAsync"], helper.Events);
    }

    [Fact]
    public void Host_ports_can_be_registered_in_parallel()
    {
        Helper helper = new();
        IContainer container = DispatchProxy.Create<IContainer, ResourceProxy>();
        ContainerType[] types = [ContainerType.SqlServer, ContainerType.KurrentDb, ContainerType.SecurityService,
            ContainerType.MessagingService, ContainerType.TransactionProcessor, ContainerType.FileProcessor];
        Parallel.For(0, 2000, i => helper.SetHostPort(types[i % types.Length], container));
        foreach (ContainerType type in types)
            Assert.Equal(12345, helper.GetHostPort(type));
    }

    [Fact]
    public async Task Subscription_failure_stops_creation_and_reports_error()
    {
        Helper helper = new() { TestId = Guid.NewGuid() };
        helper.SetupContainerNames();
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => helper.CreateSubscriptions(CancellationToken.None));
        Assert.Contains("subscription unavailable", error.Message);
        Assert.Equal(1, helper.SubscriptionAttempts);
    }
}
