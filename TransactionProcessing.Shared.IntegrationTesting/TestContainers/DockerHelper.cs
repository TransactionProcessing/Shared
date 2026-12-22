using System.Threading;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using TransactionProcessing.Shared.Serialisation;

namespace TransactionProcessing.Shared.IntegrationTesting.TestContainers;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

public abstract class DockerHelper : BaseDockerHelper
{
    private Boolean stoppingHookPending;

    protected DockerHelper(Boolean skipHealthChecks=false) :base(skipHealthChecks){
        StringSerialiser.Initialise(new SystemTextJsonSerializer(new System.Text.Json.JsonSerializerOptions()));
    }

    protected Func<ContainerBuilder> GetContainerBuilder(DockerServices service) =>
        DockerServiceCatalog.Get(service).ContainerType switch
        {
            ContainerType.SqlServer => this.ConfigureSqlContainer,
            ContainerType.KurrentDb => this.SetupKurrentDbContainer,
            ContainerType.MessagingService => this.SetupMessagingServiceContainer,
            ContainerType.SecurityService => this.SetupSecurityServiceContainer,
            ContainerType.CallbackHandler => this.SetupCallbackHandlerContainer,
            ContainerType.TestHost => this.SetupTestHostContainer,
            ContainerType.TransactionProcessor => this.SetupTransactionProcessorContainer,
            ContainerType.FileProcessor => this.SetupFileProcessorContainer,
            ContainerType.TransactionProcessorAcl => this.SetupTransactionProcessorAclContainer,
            ContainerType.ConfigurationHost => this.SetupConfigHostContainer,
            ContainerType.ConfigurationService => this.SetupConfigurationServiceContainer,
            ContainerType.EstateManagementUI => this.SetupEstateManagementUiContainer,
            ContainerType.EstateReporting => this.SetupEstateReportingContainer,
            ContainerType.SubscriptionService => this.SetupSubscriptionServiceContainer,
            _ => throw new InvalidOperationException($"No container builder exists for [{service}].")
        };
    
    protected virtual void SetHostTraceFolder(String scenarioName, DateTimeOffset? runStartedAt = null) {
        String ciEnvVar = Environment.GetEnvironmentVariable("CI");

        Boolean isCI = (!String.IsNullOrEmpty(ciEnvVar) && String.Compare(ciEnvVar, Boolean.TrueString, StringComparison.InvariantCultureIgnoreCase) == 0);
        Boolean isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        this.HostTraceFolder = BuildHostTraceFolderPath(scenarioName, runStartedAt, isCI, isWindows);
        
        if (Directory.Exists(this.HostTraceFolder) == false){
            this.Trace($"[{this.HostTraceFolder}] does not exist");
            Directory.CreateDirectory(this.HostTraceFolder);
            this.Trace($"[{this.HostTraceFolder}] created");
        }
        else{
            this.Trace($"[{this.HostTraceFolder}] already exists");
        }
        
        this.Trace($"HostTraceFolder is [{this.HostTraceFolder}]");
    }

    protected static String BuildHostTraceFolderPath(
        String scenarioName,
        DateTimeOffset? runStartedAt,
        Boolean isCI,
        Boolean isWindows)
    {
        String rootFolder = isWindows
            ? (isCI ? @"C:\Users\runneradmin\trace" : @"C:\home\integrationtests")
            : (isCI ? "/home/runner/trace" : "/home/integrationtests");

        return runStartedAt is null
            ? Path.Combine(rootFolder, scenarioName)
            : Path.Combine(
                rootFolder,
                scenarioName,
                runStartedAt.Value.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
                runStartedAt.Value.ToString("HHmm", CultureInfo.InvariantCulture));
    }

    
    public override async Task StartContainersForScenarioRun(
        String scenarioName,
        DockerServices dockerServices,
        CancellationToken cancellationToken){

        cancellationToken.ThrowIfCancellationRequested();
        DockerServiceCatalog.ValidateServices(dockerServices);
        // A scenario uses one snapshot of the legacy setting, even if a derived builder changes it.
        Boolean skipHealthChecks = this.SkipHealthChecks;
        this.IntegrationTestCertificate ??= IntegrationTestCertificate.Create();
        this.stoppingHookPending = true;
        try
        {
            this.RequiredDockerServices = dockerServices;

            this.IsSecureKurrentDb = Environment.GetEnvironmentVariable("IsSecureEventStore") switch
            {
                null => false,
                { Length: 0 } => false,
                "false" => false,
                _ => true
            };
            this.SetHostTraceFolder(scenarioName, this.SharedSqlServerFixture?.StartedAt);

            this.TestId = Guid.NewGuid();

            this.Trace($"Test Id is {this.TestId}");

            this.SetupContainerNames();
            if (this.SharedSqlServerFixture is not null)
            {
                this.SqlServerContainerName = this.SharedSqlServerFixture.ContainerName;
            }

            this.ClientDetails = ("serviceClient", "Secret1");

            INetwork testNetwork;
            if (this.SharedSqlServerFixture is null)
            {
                testNetwork = await this.SetupTestNetwork();
                this.RegisterNetwork(testNetwork, DockerResourceOwnership.Owned);
            }
            else
            {
                testNetwork = this.SharedSqlServerFixture.Network;
            }

            List<INetwork> networks = [
                testNetwork,
        ];

            async Task StartWithTrace(Func<DotNet.Testcontainers.Builders.ContainerBuilder> setupContainer, DockerServices service)
            {
                DateTimeOffset startedAt = DateTimeOffset.UtcNow;
                this.Trace($"Starting container [{service}]");
                await StartContainer2(setupContainer, networks, service, cancellationToken, skipHealthChecks);
                if (service == DockerServices.ConfigurationService)
                {
                    await this.SeedConfigurationServiceAsync(cancellationToken).ConfigureAwait(false);
                }

                TimeSpan elapsed = DateTimeOffset.UtcNow - startedAt;
                this.Trace($"Container [{service}] started in {elapsed.TotalSeconds:N1}s");
            }

            DockerServices servicesForStartup = GetServicesForStartup(
                this.RequiredDockerServices,
                this.SharedSqlServerFixture is not null);

            foreach (IReadOnlyList<DockerServices> startupGroup in this.GetStartupGroups())
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (DockerServices service in startupGroup)
                {
                    _ = DockerServiceCatalog.Get(service);
                }

                await Task.WhenAll(startupGroup
                    .Where(service => (servicesForStartup & service) == service)
                    .Select(service => StartWithTrace(this.GetContainerBuilder(service), service)));
            }

            await this.LoadEventStoreProjections(cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            await this.CreateSubscriptions(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            await this.OnScenarioStarted(scenarioName, dockerServices, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (Exception startupException)
        {
            try
            {
                await this.StopContainersForScenarioRun(DockerServices.None).ConfigureAwait(false);
            }
            catch (Exception cleanupException)
            {
                throw new AggregateException(
                    "Scenario container startup failed and cleanup also failed.",
                    startupException,
                    cleanupException);
            }

            throw;
        }
        finally
        {
            this.SkipHealthChecks = skipHealthChecks;
        }
    }

    public void DisposeIntegrationTestCertificate()
    {
        if (this.Containers.Count > 0 || this.TestNetworks.Count > 0)
            throw new InvalidOperationException("The scenario certificate is still required by retained resources.");

        this.IntegrationTestCertificate?.Dispose();
        this.IntegrationTestCertificate = null;
    }

    public override async Task StopContainersForScenarioRun(
    DockerServices sharedDockerServices)
    {
        List<Exception> cleanupErrors = [];
        if (this.stoppingHookPending)
        {
            this.stoppingHookPending = false;
            try
            {
                await this.OnScenarioStopping(sharedDockerServices, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                cleanupErrors.Add(ex);
            }
        }

        foreach ((DockerServices service, IContainer container)
                 in this.Containers.AsEnumerable().Reverse().ToList())
        {
            if (this.IsBorrowed(container) ||
                (service != DockerServices.None && (sharedDockerServices & service) == service))
            {
                continue;
            }

            try
            {
                await this.CleanUpContainer(container).ConfigureAwait(false);
                this.Containers.RemoveAll(entry => ReferenceEquals(entry.Item2, container));
            }
            catch (Exception ex)
            {
                this.Trace($"Failed to stop container [{service}]");
                cleanupErrors.Add(ex);
            }
        }

        // Retained or failed containers may still depend on the network and certificate.
        if (this.Containers.Count == 0)
        {
            foreach (INetwork network in this.TestNetworks.AsEnumerable().Reverse().ToList())
            {
                if (this.IsBorrowed(network))
                {
                    this.ReleaseBorrowedNetwork(network);
                    continue;
                }

                try
                {
                    await this.CleanUpNetwork(network).ConfigureAwait(false);
                    this.TestNetworks.RemoveAll(entry => ReferenceEquals(entry, network));
                }
                catch (Exception ex)
                {
                    this.Trace("Failed to remove Docker network");
                    cleanupErrors.Add(ex);
                }
            }
        }

        if (this.Containers.Count == 0 && this.TestNetworks.Count == 0)
        {
            try
            {
                this.DisposeIntegrationTestCertificate();
            }
            catch (Exception ex)
            {
                cleanupErrors.Add(ex);
            }
        }

        if (cleanupErrors.Count > 0)
        {
            throw new AggregateException(
                "One or more integration-test resources failed to clean up.",
                cleanupErrors);
        }
    }

    /// <summary>
    /// Runs after container readiness, configuration seeding, projections and subscriptions.
    /// Startup cancellation is passed through. Failures trigger scenario cleanup.
    /// </summary>
    protected virtual Task OnScenarioStarted(
        String scenarioName,
        DockerServices dockerServices,
        CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Runs before containers are stopped, including during cleanup of partial startup.
    /// Cleanup uses a non-cancelled token and continues if the hook fails.
    /// Shared services are identified by <paramref name="sharedDockerServices"/>.
    /// </summary>
    protected virtual Task OnScenarioStopping(
        DockerServices sharedDockerServices,
        CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Starts an additional scenario container outside the service catalog. The container is registered
    /// before startup and remains tracked if readiness or cleanup fails. Call from OnScenarioStarted
    /// so failures participate in the scenario's normal cleanup boundary.
    /// </summary>
    protected async Task<IContainer> StartExtensionContainer(
        Func<ContainerBuilder> buildContainer,
        IReadOnlyList<INetwork> networks,
        Func<IContainer, CancellationToken, Task> waitForReadiness,
        CancellationToken cancellationToken,
        DockerResourceOwnership ownership = DockerResourceOwnership.Owned)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ContainerBuilder builder = buildContainer();
        foreach (INetwork network in networks)
            builder = builder.WithNetwork(network);

        IContainer container = builder.Build();
        this.RegisterContainer(DockerServices.None, container, ownership);
        try
        {
            await container.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception startupException)
        {
            if (ownership == DockerResourceOwnership.Owned)
            {
                this.MarkContainerForDisposal(container);
                try
                {
                    await this.CleanUpContainer(container).ConfigureAwait(false);
                    this.Containers.RemoveAll(entry => ReferenceEquals(entry.Item2, container));
                }
                catch (Exception cleanupException)
                {
                    throw new AggregateException("Extension startup and cleanup failed.", startupException, cleanupException);
                }
            }
            throw;
        }

        await waitForReadiness(container, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return container;
    }

    protected static IReadOnlyList<(DockerServices service, IContainer container)> RetainSharedContainers(
        IEnumerable<(DockerServices service, IContainer container)> containers,
        DockerServices sharedDockerServices)
    {
        return containers
            .Where(container => (sharedDockerServices & container.service) == container.service)
            .ToList();
    }

    public abstract Task CreateSubscriptions(CancellationToken cancellationToken);
}
