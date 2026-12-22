using System.Reflection;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using TransactionProcessing.Shared.IntegrationTesting.TestContainers;

namespace TransactionProcessing.Shared.IntegrationTesting.UnitTests;

public class DockerConfigurationTests
{
    private sealed class Helper : DockerHelper
    {
        public override Task CreateSubscriptions(CancellationToken cancellationToken) => Task.CompletedTask;

        public override Dictionary<string, string> GetCommonEnvironmentVariables() =>
            new() { ["Shared"] = "common", ["Service"] = "common", ["Derived"] = "common", ["Scenario"] = "common" };

        public override Dictionary<string, string> GetAdditionalVariables(ContainerType containerType)
        {
            Dictionary<string, string> result = base.GetAdditionalVariables(containerType);
            result["Derived"] = "derived";
            result["Scenario"] = "derived";
            return result;
        }

        public Dictionary<string, string> BuildVariables() =>
            this.BuildEnvironmentVariables(ContainerType.CallbackHandler,
                new() { ["Service"] = "service", ["Derived"] = "service" });

        public int? RequestedPort(ContainerType type) => this.HostPorts.TryGetValue(type, out int port) ? port : null;

        public ContainerBuilder BindPort(ContainerType type, int containerPort) =>
            this.BindHostPort(new ContainerBuilder("hello-world"), type, containerPort);
    }

    private sealed class HttpTestHostHelper : DockerHelper
    {
        public HttpTestHostHelper() => this.Logger = TransactionProcessing.Shared.Logger.NullLogger.Instance;

        protected override Boolean UseHttpsForTestHost => false;
        protected override Int32? KurrentDbConnectionDeadlineMilliseconds => 240000;
        public override Task CreateSubscriptions(CancellationToken cancellationToken) => Task.CompletedTask;
        public DockerReadiness Readiness => this.ResolveReadinessPolicy(DockerServices.TestHost, false);
        public string ConnectionString => this.GenerateKurrentDbConnectionString();
        public ContainerBuilder BuildTestHost()
        {
            this.HostTraceFolder = Path.GetTempPath();
            this.SetupContainerNames();
            return this.SetupTestHostContainer();
        }
    }

    [Fact]
    public void Http_test_host_uses_matching_readiness_and_preserves_connection_settings()
    {
        HttpTestHostHelper helper = new();
        ContainerBuilder builder = helper.BuildTestHost();
        PropertyInfo property = typeof(ContainerBuilder).GetProperty(
            "DockerResourceConfiguration", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)!;
        IContainerConfiguration configuration = Assert.IsAssignableFrom<IContainerConfiguration>(property.GetValue(builder));

        Assert.Equal(DockerReadiness.HttpHealth, helper.Readiness);
        Assert.Contains("http://*:9000", configuration.Environments["urls"]);
        Assert.Contains("ConnectionStrings:AgencyBankingReadModel", configuration.Environments.Keys);
        Assert.DoesNotContain("ServiceOptions:KestrelOptions:Path", configuration.Environments.Keys);
        Assert.EndsWith("?tls=false&defaultDeadline=240000", helper.ConnectionString);
    }

    [Fact]
    public void EnvironmentLayersFollowPrecedenceAndLeaveInputsUnchanged()
    {
        Helper helper = new();
        helper.AdditionalVariables[ContainerType.CallbackHandler] = new() { ["scenario"] = "scenario" };

        Dictionary<string, string> variables = helper.BuildVariables();

        Assert.Equal("common", variables["Shared"]);
        Assert.Equal("service", variables["Service"]);
        Assert.Equal("derived", variables["Derived"]);
        Assert.Equal("scenario", variables["Scenario"]);
        Assert.Equal("scenario", helper.AdditionalVariables[ContainerType.CallbackHandler]["scenario"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("bad image")]
    public void InvalidImageNamesAreRejected(string? image)
    {
        Helper helper = new();
        Assert.Throws<ArgumentException>(() => helper.SetImageDetails(ContainerType.CallbackHandler, (image!, false)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(65536)]
    public void InvalidPortsAreRejected(int port)
    {
        Helper helper = new();
        Assert.Throws<ArgumentOutOfRangeException>(() => helper.SetHostPort(ContainerType.CallbackHandler, port));
    }

    [Fact]
    public void PortZeroRestoresDynamicBinding()
    {
        Helper helper = new();
        helper.SetHostPort(ContainerType.CallbackHandler, 15001);
        Assert.Equal(15001, helper.RequestedPort(ContainerType.CallbackHandler));
        helper.SetHostPort(ContainerType.CallbackHandler, 0);
        Assert.Null(helper.RequestedPort(ContainerType.CallbackHandler));
    }

    [Fact]
    public void UnknownPortTypeIsRejected()
    {
        Helper helper = new();
        Assert.Throws<ArgumentOutOfRangeException>(() => helper.SetHostPort(ContainerType.NotSet, 1234));
    }

    [Fact]
    public void FixedBindingMapsTheContainerPortToTheRequestedHostPort()
    {
        Helper helper = new();
        helper.SetHostPort(ContainerType.SqlServer, 15001);
        ContainerBuilder builder = helper.BindPort(ContainerType.SqlServer, 1433);
        PropertyInfo? property = typeof(ContainerBuilder).GetProperty(
            "DockerResourceConfiguration", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
        IContainerConfiguration configuration = Assert.IsAssignableFrom<IContainerConfiguration>(property!.GetValue(builder));

        var binding = Assert.Single(configuration.PortBindings);
        Assert.Equal("1433", binding.Key);
        Assert.Equal("15001", binding.Value);
    }

    [Theory]
    [InlineData(ContainerType.CallbackHandler, "callbackhandler")]
    [InlineData(ContainerType.FileProcessor, "fileprocessor")]
    [InlineData(ContainerType.SecurityService, "securityservice")]
    [InlineData(ContainerType.TransactionProcessor, "transactionprocessor")]
    [InlineData(ContainerType.ConfigurationService, "configurationservice:latest")]
    public void LocalImageOverridesRemainSupported(ContainerType type, string image)
    {
        Helper helper = new();
        helper.SetImageDetails(type, (image, false));

        var result = Assert.IsType<TransactionProcessing.UnionResults.Success<(string imageName, bool useLatest)>>(
            helper.GetImageDetails(type).Value);
        Assert.Equal((image, false), result.Value);
    }
}
