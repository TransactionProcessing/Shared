using DotNet.Testcontainers.Builders;
using TransactionProcessing.Shared.IntegrationTesting.TestContainers;
using TransactionProcessing.UnionResults;

namespace TransactionProcessing.Shared.IntegrationTesting.UnitTests;

public class DockerServiceCatalogTests
{
    private sealed class TestHelper : DockerHelper
    {
        public override Task CreateSubscriptions(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class OverrideHelper : DockerHelper
    {
        public bool CallbackBuilderCalled { get; private set; }

        public override Task CreateSubscriptions(CancellationToken cancellationToken) => Task.CompletedTask;

        public override ContainerBuilder SetupCallbackHandlerContainer()
        {
            this.CallbackBuilderCalled = true;
            return new ContainerBuilder("hello-world");
        }

        public void ResolveCallbackBuilder() => this.GetContainerBuilder(DockerServices.CallbackHandler)();

        public void ResolveAllBuilders()
        {
            foreach (DockerServiceMetadata service in DockerServiceCatalog.Services)
                Assert.NotNull(this.GetContainerBuilder(service.Service));
        }
    }

    [Fact]
    public void BuilderResolutionPreservesVirtualOverrides()
    {
        OverrideHelper helper = new();
        helper.ResolveAllBuilders();
        helper.ResolveCallbackBuilder();

        Assert.True(helper.CallbackBuilderCalled);
    }

    [Fact]
    public void EveryServiceHasOneExpectedMapping()
    {
        (DockerServices Service, ContainerType Type, int Port, string Prefix, DockerReadiness Readiness, string Image)[] expected =
        [
            (DockerServices.SqlServer, ContainerType.SqlServer, DockerPorts.SqlServerDockerPort, "sqlserver", DockerReadiness.Sql, "mcr.microsoft.com/mssql/server:2025-latest"),
            (DockerServices.KurrentDb, ContainerType.KurrentDb, DockerPorts.KurrentDbHttpDockerPort, "kurrentdb", DockerReadiness.KurrentDb, "kurrentplatform/kurrentdb:26.2.2"),
            (DockerServices.MessagingService, ContainerType.MessagingService, DockerPorts.MessagingServiceDockerPort, "messaging", DockerReadiness.HttpsHealth, "stuartferguson/messagingservice:master"),
            (DockerServices.SecurityService, ContainerType.SecurityService, DockerPorts.SecurityServiceDockerPort, "securityservice", DockerReadiness.HttpsHealth, "stuartferguson/securityservice:master"),
            (DockerServices.CallbackHandler, ContainerType.CallbackHandler, DockerPorts.CallbackHandlerDockerPort, "callbackhandler", DockerReadiness.HttpsHealth, "stuartferguson/callbackhandler:master"),
            (DockerServices.TestHost, ContainerType.TestHost, DockerPorts.TestHostPort, "testhosts", DockerReadiness.HttpsHealth, "stuartferguson/testhosts:master"),
            (DockerServices.TransactionProcessor, ContainerType.TransactionProcessor, DockerPorts.TransactionProcessorDockerPort, "transaction", DockerReadiness.HttpsHealth, "stuartferguson/transactionprocessor:master"),
            (DockerServices.FileProcessor, ContainerType.FileProcessor, DockerPorts.FileProcessorDockerPort, "fileprocessor", DockerReadiness.HttpsHealth, "stuartferguson/fileprocessor:master"),
            (DockerServices.TransactionProcessorAcl, ContainerType.TransactionProcessorAcl, DockerPorts.TransactionProcessorAclDockerPort, "transactionacl", DockerReadiness.HttpsHealth, "stuartferguson/transactionprocessoracl:master"),
            (DockerServices.ConfigurationHost, ContainerType.ConfigurationHost, DockerPorts.ConfigHostDockerPort, "mobileconfighost", DockerReadiness.HttpsHealth, "stuartferguson/mobileconfiguration:master"),
            (DockerServices.ConfigurationService, ContainerType.ConfigurationService, DockerPorts.ConfigServiceDockerPort, "configservice", DockerReadiness.HttpsHealth, "stuartferguson/configurationservice:master"),
            (DockerServices.EstateManagementUI, ContainerType.EstateManagementUI, DockerPorts.EstateManagementUIDockerPort, "estateadministrationui", DockerReadiness.HttpsHealth, "stuartferguson/estatemanagementui:master"),
            (DockerServices.EstateReporting, ContainerType.EstateReporting, DockerPorts.EstateReportingDockerPort, "estatereporting", DockerReadiness.HttpsHealth, "stuartferguson/estatereportingapi:master"),
            (DockerServices.SubscriptionService, ContainerType.SubscriptionService, DockerPorts.SubscriptionServiceDockerPort, "subscriptionservice", DockerReadiness.None, "stuartferguson/subscriptionservice:master")
        ];

        Assert.Equal(Enum.GetValues<DockerServices>().Where(value => value != DockerServices.None).Order(), expected.Select(item => item.Service).Order());
        Assert.Equal(expected.Length, DockerServiceCatalog.Services.Count);
        TestHelper helper = new();
        foreach (var item in expected)
        {
            DockerServiceMetadata service = DockerServiceCatalog.Get(item.Service);
            Assert.Equal(item.Type, service.ContainerType);
            Assert.Equal(item.Port, service.ContainerPort);
            Assert.Equal(item.Prefix, service.NamePrefix);
            Assert.Equal(item.Readiness, service.Readiness);
            Assert.True(DockerServiceCatalog.TryGet(item.Type, out DockerServiceMetadata? byType));
            Assert.Same(service, byType);
            var image = Assert.IsType<Success<(string imageName, bool useLatest)>>(helper.GetImageDetails(item.Type).Value);
            Assert.Equal((item.Image, true), image.Value);
        }
    }

    [Fact]
    public async Task UnknownFlagsAreRejectedBeforeCreatingResources()
    {
        TestHelper helper = new();
        DockerServices invalid = DockerServices.SqlServer | (DockerServices)(1 << 20);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            helper.StartContainersForScenarioRun("invalid", invalid, CancellationToken.None));
    }

    [Fact]
    public void ServiceLookupRequiresASingleSupportedFlag()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DockerServiceCatalog.Get(DockerServices.None));
        Assert.Throws<ArgumentOutOfRangeException>(() => DockerServiceCatalog.Get(DockerServices.SqlServer | DockerServices.KurrentDb));
    }
}
