using TransactionProcessing.Shared.IntegrationTesting;
using TransactionProcessing.Shared.IntegrationTesting.TestContainers;
using TransactionProcessing.UnionResults;

namespace TransactionProcessing.Shared.IntegrationTesting.UnitTests;

public class DockerHelperCompatibilityTests
{
    private sealed class InspectableHelper : DockerHelper
    {
        public override Task CreateSubscriptions(CancellationToken cancellationToken) => Task.CompletedTask;

        public int? GetRequestedPort(ContainerType type) =>
            this.HostPorts.TryGetValue(type, out int port) ? port : null;

        public static DockerServices GetStartupServices(DockerServices services, bool sharedSql) =>
            GetServicesForStartup(services, sharedSql);
    }

    private sealed class CustomVariablesHelper : DockerHelper
    {
        public override Task CreateSubscriptions(CancellationToken cancellationToken) => Task.CompletedTask;

        public override Dictionary<string, string> GetAdditionalVariables(ContainerType containerType)
        {
            Dictionary<string, string> variables = base.GetAdditionalVariables(containerType);
            variables["CustomSetting"] = containerType.ToString();
            return variables;
        }
    }

    [Fact]
    public void Additional_variables_preserve_service_settings_and_virtual_customisation()
    {
        CustomVariablesHelper helper = new();
        helper.AdditionalVariables[ContainerType.CallbackHandler] = new() { ["Feature:Enabled"] = "true" };

        Dictionary<string, string> variables = helper.GetAdditionalVariables(ContainerType.CallbackHandler);

        Assert.Equal("true", variables["Feature:Enabled"]);
        Assert.Equal("callback-handler", variables["HealthMonitoring:Service:ServiceId"]);
        Assert.Equal("CallbackHandler", variables["CustomSetting"]);
        Assert.False(helper.AdditionalVariables[ContainerType.CallbackHandler].ContainsKey("CustomSetting"));
    }

    [Fact]
    public void Additional_variables_currently_reject_duplicate_logging_defaults()
    {
        InspectableHelper helper = new();
        helper.AdditionalVariables[ContainerType.CallbackHandler] = new()
        {
            ["Logging:LogLevel:Default"] = "Debug"
        };

        Assert.Throws<ArgumentException>(() => helper.GetAdditionalVariables(ContainerType.CallbackHandler));
    }

    [Fact]
    public void Image_override_replaces_an_existing_default()
    {
        InspectableHelper helper = new();
        helper.SetImageDetails(ContainerType.CallbackHandler, ("callbackhandler:local", false));

        var result = helper.GetImageDetails(ContainerType.CallbackHandler);

        var image = Assert.IsType<Success<(string imageName, bool useLatest)>>(result.Value);
        Assert.Equal(("callbackhandler:local", false), image.Value);
    }

    [Fact]
    public void Image_override_currently_ignores_unknown_types()
    {
        InspectableHelper helper = new();
        helper.SetImageDetails(ContainerType.NotSet, ("unused:local", false));

        Assert.NotEmpty(helper.GetImageDetails(ContainerType.NotSet).GetErrors());
    }

    [Fact]
    public void Requested_port_can_be_replaced_before_a_container_starts()
    {
        InspectableHelper helper = new();
        helper.SetHostPort(ContainerType.SecurityService, 15001);
        helper.SetHostPort(ContainerType.SecurityService, 15002);

        Assert.Equal(15002, helper.GetRequestedPort(ContainerType.SecurityService));
        Assert.Equal(0, helper.GetHostPort(ContainerType.SecurityService));
    }

    [Fact]
    public void Shared_sql_is_excluded_from_scenario_startup()
    {
        DockerServices requested = DockerServices.SqlServer | DockerServices.KurrentDb;

        Assert.Equal(DockerServices.KurrentDb, InspectableHelper.GetStartupServices(requested, true));
        Assert.Equal(requested, InspectableHelper.GetStartupServices(requested, false));
    }
}
