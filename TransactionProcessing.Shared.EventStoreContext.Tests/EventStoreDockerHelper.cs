using System.Diagnostics;
using KurrentDB.Client;
using TransactionProcessing.Shared.IntegrationTesting;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;

namespace TransactionProcessing.Shared.EventStoreContext.Tests;

public class EventStoreDockerHelper : TransactionProcessing.Shared.IntegrationTesting.Docker.NewDockerHelper
{
    private readonly Guid fixtureId = Guid.NewGuid();
    private Boolean containersStarted;

    public async Task StartContainers(
        Boolean isSecureEventStore,
        String testName,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (this.containersStarted)
            return;

        this.SetHostTraceFolder(testName);
        this.ScenarioName = testName;
        await this.StartContainersForScenarioRun(testName, DockerServices.KurrentDb, cancellationToken);
        this.containersStarted = true;
    }

    protected override IReadOnlyList<IReadOnlyList<DockerServices>> GetStartupGroups() => [];

    protected override Task LoadEventStoreProjections(CancellationToken cancellationToken) => Task.CompletedTask;

    public override Task CreateSubscriptions(CancellationToken cancellationToken) => Task.CompletedTask;

    protected override async Task OnScenarioStarted(
        String scenarioName, DockerServices services, CancellationToken cancellationToken)
    {
        // Nothing actually needed here
    }

    public override async Task StartContainersForScenarioRun(
        String scenarioName,
        DockerServices services,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        this.TestId = Guid.NewGuid();
        String networkName = $"eventstoretestnetwork{this.TestId:N}";
        INetwork networkService = await this.SetupTestNetwork(networkName, true);
        this.SetupContainerNames();

        this.RequiredDockerServices = services;
        
        ContainerBuilder SetupInsecureEventStoreContainerLocal()
        {
            this.ContainerNames[ContainerType.KurrentDb] = "UnitTestKurrentDb_Insecure";
            
            return this.ConfigureKurrentDbContainer().WithReuse(true);
        }

        await this.StartContainer(SetupInsecureEventStoreContainerLocal,
                                  new List<INetwork> {
                                                                networkService
                                                            },
                                  DockerServices.KurrentDb,
                                  cancellationToken);
    }

    public KurrentDBClientSettings CreateEventStoreClientSettings(Boolean secureEventStore, TimeSpan? deadline = null, String userName = "admin", String password = "changeit")
    {
        String connectionString = $"esdb://{userName}:{password}@127.0.0.1:{this.HostPorts[ContainerType.KurrentDb]}?tls=false";

        KurrentDBClientSettings settings = KurrentDBClientSettings.Create(connectionString);
        settings.ConnectivitySettings.Insecure = true;
        settings.DefaultDeadline = deadline;

        if (!secureEventStore)
        {
            settings.CreateHttpMessageHandler = () => new SocketsHttpHandler
            {
                SslOptions =
                {
                    RemoteCertificateValidationCallback = (_, _, _, _) => true,
                }
            };
        }

        return settings;
    }

    public Task PauseKurrentDbContainer()
    {
        return this.RunDockerCommand($"pause {this.ContainerNames[ContainerType.KurrentDb]}");
    }

    public Task UnpauseKurrentDbContainer()
    {
        return this.RunDockerCommand($"unpause {this.ContainerNames[ContainerType.KurrentDb]}");
    }

    public Task StopEventStoreContainer()
    {
        return this.RunDockerCommand($"stop -t 0 {this.ContainerNames[ContainerType.KurrentDb]}");
    }

    public Task StartKurrentDbContainer()
    {
        return this.RunDockerCommand($"start {this.ContainerNames[ContainerType.KurrentDb]}");
    }

    private async Task RunDockerCommand(String arguments)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = "docker",
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("Unable to start docker command.");
        String standardOutput = await process.StandardOutput.ReadToEndAsync();
        String standardError = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Docker command failed: {arguments}. Stdout: {standardOutput}. Stderr: {standardError}");
        }
    }
}
