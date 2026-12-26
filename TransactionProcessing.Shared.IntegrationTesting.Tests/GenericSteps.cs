using TransactionProcessing.Shared.IntegrationTesting.Docker;

namespace TransactionProcessing.Shared.IntegrationTesting.Tests;

using TransactionProcessing.Shared.IntegrationTesting.TestContainers;

using Logger;
using NLog;
using Reqnroll;

public class TestDockerHelper : NewDockerHelper{
    public TestDockerHelper(SqlServerTestRunFixture? sharedSql = null) : base(sharedSql)
    {
        this.SetImageDetails(ContainerType.ConfigurationService, ("configurationservice:latest", false));
    }
}

[Binding]
[Scope(Tag = "base")]
public class GenericSteps
{
    private readonly ScenarioContext ScenarioContext;

    private readonly TestingContext TestingContext;
    
    public GenericSteps(ScenarioContext scenarioContext, TestingContext testingContext)
    {
        this.ScenarioContext = scenarioContext;
        this.TestingContext = testingContext;
    }

    [BeforeScenario()]
    public async Task StartSystem() {
        // Initialise a logger
        String scenarioName = this.ScenarioContext.ScenarioInfo.Title.Replace(" ", String.Empty);
        NlogLogger logger = new();
        logger.Initialise(LogManager.GetLogger(scenarioName), scenarioName);
        LogManager.Setup().SetupLogFactory(setup => setup.AddCallSiteHiddenAssembly(typeof(NlogLogger).Assembly));

        this.TestingContext.DockerHelper = new TestDockerHelper(SharedSqlRunHooks.Sql);
        this.TestingContext.DockerHelper.Logger = logger;

        DockerServices services = DockerServices.SqlServer 
                                  | DockerServices.KurrentDb 
                                  | DockerServices.MessagingService 
                                  | DockerServices.SecurityService 
                                  | DockerServices.CallbackHandler 
                                  | DockerServices.FileProcessor 
                                  | DockerServices.TestHost 
                                  | DockerServices.TransactionProcessor 
                                  | DockerServices.TransactionProcessorAcl 
                                  | DockerServices.ConfigurationHost 
                                  | DockerServices.EstateManagementUI 
                                  | DockerServices.EstateReporting 
                                  | DockerServices.SubscriptionService 
                                  | DockerServices.ConfigurationService
                                  ;

        this.TestingContext.Logger = logger;
        this.TestingContext.Logger.LogInformation("About to Start Containers for Scenario Run");
        this.TestingContext.DockerHelper.ScenarioName = scenarioName;
        System.Diagnostics.Stopwatch startupTimer = System.Diagnostics.Stopwatch.StartNew();
        
        try
        {
            await this.TestingContext.DockerHelper.StartContainersForScenarioRun(scenarioName, services, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            startupTimer.Stop();
            this.TestingContext.Logger.LogInformation($"Scenario infrastructure startup completed in {startupTimer.Elapsed.TotalSeconds:N1}s");
        }
        this.TestingContext.Logger.LogInformation("Containers for Scenario Run Started");
    }

    

    [AfterScenario()]
    public async Task StopSystem(){
        DockerServices sharedDockerServices = DockerServices.None;

        this.TestingContext.Logger.LogInformation("About to Stop Containers for Scenario Run");
        await this.TestingContext.DockerHelper.StopContainersForScenarioRun(sharedDockerServices).ConfigureAwait(false);
        this.TestingContext.Logger.LogInformation("Containers for Scenario Run Stopped");
    }
}
