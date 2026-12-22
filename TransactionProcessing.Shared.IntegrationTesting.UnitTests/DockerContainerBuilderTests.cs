using System.Reflection;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using TransactionProcessing.Shared.Logger;
using TransactionProcessing.Shared.IntegrationTesting.TestContainers;

namespace TransactionProcessing.Shared.IntegrationTesting.UnitTests;

public class DockerContainerBuilderTests
{
    private sealed class Helper : DockerHelper
    {
        public Helper()
        {
            this.Logger = new NullLogger();
            this.TestId = Guid.NewGuid();
            this.SetupContainerNames();
        }

        public override Task CreateSubscriptions(CancellationToken cancellationToken) => Task.CompletedTask;

        public ContainerBuilder CreateCallbackBuilder() =>
            this.CreateContainerBuilder(ContainerType.CallbackHandler, this.CallbackHandlerContainerName,
                new() { ["Example"] = "value" });
    }

    private static IContainerConfiguration Configuration(ContainerBuilder builder)
    {
        PropertyInfo? property = typeof(ContainerBuilder).GetProperty(
            "DockerResourceConfiguration", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
        return Assert.IsAssignableFrom<IContainerConfiguration>(property!.GetValue(builder));
    }

    [Fact]
    public void ApplicationBuilderUsesConfiguredImageNameAndPort()
    {
        Helper helper = new();
        helper.SetImageDetails(ContainerType.CallbackHandler, ("callbackhandler:local", false));
        helper.SetHostPort(ContainerType.CallbackHandler, 15010);

        IContainerConfiguration configuration = Configuration(helper.CreateCallbackBuilder());

        Assert.Equal("callbackhandler:local", configuration.Image.FullName);
        Assert.StartsWith("callbackhandler", configuration.Name);
        Assert.Equal("value", configuration.Environments["Example"]);
        Assert.Equal("15010", configuration.PortBindings[DockerPorts.CallbackHandlerDockerPort.ToString()]);
    }

    [Fact]
    public void ApplicationBuilderRequiresAnInitialisedCertificate()
    {
        Helper helper = new();

        Assert.Throws<InvalidOperationException>(() => helper.SetupCallbackHandlerContainer());
    }

    [Fact]
    public void SqlKeepsItsEnvironmentAndFixedPort()
    {
        Helper helper = new();
        helper.SqlCredentials = ("sa", "test-password");
        helper.SetHostPort(ContainerType.SqlServer, 15001);

        IContainerConfiguration configuration = Configuration(helper.ConfigureSqlContainer());

        Assert.Equal("Y", configuration.Environments["ACCEPT_EULA"]);
        Assert.Equal("test-password", configuration.Environments["SA_PASSWORD"]);
        Assert.Equal("15001", configuration.PortBindings[DockerPorts.SqlServerDockerPort.ToString()]);
    }

    [Fact]
    public void KurrentDbKeepsItsInsecureConfigurationAndPort()
    {
        Helper helper = new();
        helper.SetHostPort(ContainerType.KurrentDb, 12113);

        IContainerConfiguration configuration = Configuration(helper.SetupKurrentDbContainer());

        Assert.Equal("true", configuration.Environments["EVENTSTORE_INSECURE"]);
        Assert.Equal("all", configuration.Environments["EVENTSTORE_RUN_PROJECTIONS"]);
        Assert.Equal("12113", configuration.PortBindings[DockerPorts.KurrentDbHttpDockerPort.ToString()]);
    }
}
