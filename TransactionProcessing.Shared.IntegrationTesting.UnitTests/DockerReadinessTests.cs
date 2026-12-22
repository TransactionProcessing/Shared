using TransactionProcessing.Shared.IntegrationTesting.TestContainers;
using TransactionProcessing.Shared.Logger;

namespace TransactionProcessing.Shared.IntegrationTesting.UnitTests;

public class DockerReadinessTests
{
    private class Helper : DockerHelper
    {
        public Helper() => this.Logger = new NullLogger();

        public override Task CreateSubscriptions(CancellationToken cancellationToken) => Task.CompletedTask;

        public DockerReadiness Resolve(DockerServices service, bool skip) => this.ResolveReadinessPolicy(service, skip);
        public Task CheckSql(CancellationToken token) => this.DoSqlServerHealthCheck(null!, token);
        public Task CheckKurrent(CancellationToken token) => this.DoEventStoreHealthCheck(token);
        public Task CheckHttp(CancellationToken token) => this.DoHttpHealthCheck(ContainerType.CallbackHandler, "http", token);
    }

    private sealed class CustomHelper : Helper
    {
        protected override DockerReadiness GetReadinessPolicy(DockerServices service) =>
            service == DockerServices.CallbackHandler ? DockerReadiness.HttpHealth : base.GetReadinessPolicy(service);
    }

    private sealed class InvalidPolicyHelper : Helper
    {
        protected override DockerReadiness GetReadinessPolicy(DockerServices service) => (DockerReadiness)999;
    }

    [Fact]
    public void PoliciesAreSelectedForEachService()
    {
        CustomHelper helper = new();

        Assert.Equal(DockerReadiness.Sql, helper.Resolve(DockerServices.SqlServer, false));
        Assert.Equal(DockerReadiness.KurrentDb, helper.Resolve(DockerServices.KurrentDb, false));
        Assert.Equal(DockerReadiness.HttpHealth, helper.Resolve(DockerServices.CallbackHandler, false));
        Assert.Equal(DockerReadiness.HttpsHealth, helper.Resolve(DockerServices.SecurityService, false));
        Assert.Equal(DockerReadiness.None, helper.Resolve(DockerServices.SubscriptionService, false));
    }

    [Fact]
    public void GlobalSkipTakesPrecedenceOverServicePolicy()
    {
        CustomHelper helper = new();
        Assert.Equal(DockerReadiness.None, helper.Resolve(DockerServices.CallbackHandler, true));
        Assert.Equal(DockerReadiness.None, helper.Resolve(DockerServices.SqlServer, true));
    }

    [Fact]
    public void InvalidPoliciesAreRejected()
    {
        InvalidPolicyHelper helper = new();
        Assert.Throws<InvalidOperationException>(() => helper.Resolve(DockerServices.CallbackHandler, false));
    }

    [Fact]
    public void AChangedLegacyFlagDoesNotAlterTheCapturedScenarioSetting()
    {
        Helper helper = new();
        bool scenarioSkip = helper.SkipHealthChecks;
        helper.SkipHealthChecks = true;

        Assert.Equal(DockerReadiness.HttpsHealth, helper.Resolve(DockerServices.SecurityService, scenarioSkip));
        Assert.Equal(DockerReadiness.HttpsHealth, helper.Resolve(DockerServices.MessagingService, scenarioSkip));
    }

    [Fact]
    public async Task ChecksHonourCancellationBeforeConnecting()
    {
        Helper helper = new();
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => helper.CheckSql(cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => helper.CheckKurrent(cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => helper.CheckHttp(cancellation.Token));
    }
}
