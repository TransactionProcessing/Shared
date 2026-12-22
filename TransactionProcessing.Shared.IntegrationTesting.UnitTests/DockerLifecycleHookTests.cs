using System.Reflection;
using DotNet.Testcontainers.Networks;
using TransactionProcessing.Shared.IntegrationTesting;
using TransactionProcessing.Shared.IntegrationTesting.TestContainers;

namespace TransactionProcessing.Shared.IntegrationTesting.UnitTests;

public class DockerLifecycleHookTests
{
    public class NetworkProxy : DispatchProxy
    {
        public List<string> Events { get; set; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == "DeleteAsync")
            {
                this.Events.Add("network deleted");
                return Task.CompletedTask;
            }

            if (targetMethod?.Name == "DisposeAsync")
            {
                return ValueTask.CompletedTask;
            }

            throw new NotSupportedException(targetMethod?.Name);
        }
    }

    private sealed class HookHelper : DockerHelper
    {
        public HookHelper() => this.Logger = TransactionProcessing.Shared.Logger.NullLogger.Instance;

        public List<string> Events { get; } = [];
        public bool FailStart { get; init; }
        public bool FailStop { get; init; }
        public CancellationToken StartToken { get; private set; }

        protected override void SetHostTraceFolder(string scenarioName, DateTimeOffset? runStartedAt = null) { }

        public override Task<INetwork> SetupTestNetwork(string? networkName = null, bool reuseIfExists = false)
        {
            INetwork network = DispatchProxy.Create<INetwork, NetworkProxy>();
            ((NetworkProxy)(object)network).Events = this.Events;
            return Task.FromResult(network);
        }

        protected override Task LoadEventStoreProjections(CancellationToken cancellationToken)
        {
            this.Events.Add("projections");
            return Task.CompletedTask;
        }

        public override Task CreateSubscriptions(CancellationToken cancellationToken)
        {
            this.Events.Add("subscriptions");
            return Task.CompletedTask;
        }

        protected override Task OnScenarioStarted(string scenarioName, DockerServices dockerServices, CancellationToken cancellationToken)
        {
            this.Events.Add("started");
            this.StartToken = cancellationToken;
            return this.FailStart ? Task.FromException(new InvalidOperationException("start failed")) : Task.CompletedTask;
        }

        protected override Task OnScenarioStopping(DockerServices sharedDockerServices, CancellationToken cancellationToken)
        {
            this.Events.Add("stopping");
            Assert.False(cancellationToken.IsCancellationRequested);
            return this.FailStop ? Task.FromException(new InvalidOperationException("stop failed")) : Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Hooks_run_in_order_and_receive_startup_cancellation()
    {
        HookHelper helper = new();
        using CancellationTokenSource cancellation = new();
        await helper.StartContainersForScenarioRun("test", DockerServices.None, cancellation.Token);
        await helper.StopContainersForScenarioRun(DockerServices.None);

        Assert.Equal(cancellation.Token, helper.StartToken);
        Assert.Equal(["projections", "subscriptions", "started", "stopping", "network deleted"], helper.Events);
    }

    [Fact]
    public async Task Failed_start_hook_triggers_cleanup()
    {
        HookHelper helper = new() { FailStart = true };
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            helper.StartContainersForScenarioRun("test", DockerServices.None, CancellationToken.None));

        Assert.Equal("start failed", error.Message);
        Assert.Equal(["projections", "subscriptions", "started", "stopping", "network deleted"], helper.Events);
    }

    [Fact]
    public async Task Failed_stop_hook_still_cleans_up_networks()
    {
        HookHelper helper = new() { FailStop = true };
        await helper.StartContainersForScenarioRun("test", DockerServices.None, CancellationToken.None);
        AggregateException error = await Assert.ThrowsAsync<AggregateException>(() =>
            helper.StopContainersForScenarioRun(DockerServices.None));

        Assert.Equal("stop failed", Assert.Single(error.InnerExceptions).Message);
        Assert.Equal(["projections", "subscriptions", "started", "stopping", "network deleted"], helper.Events);
    }
}
