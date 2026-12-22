using System.Diagnostics;
using System.Threading;
using KurrentDB.Client;
using TransactionProcessing.Shared.IntegrationTesting;
using TransactionProcessing.Shared.IntegrationTesting.TestContainers;

namespace TransactionProcessing.Shared.EventStoreContext.Tests;

public class EventStoreDockerHelper : TransactionProcessing.Shared.IntegrationTesting.TestContainers.DockerHelper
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
        async Task StartKurrentDb(Boolean secure)
        {
            this.IsSecureKurrentDb = secure;
            this.KurrentDbContainerName = $"unittestkurrentdb_{(secure ? "secure" : "insecure")}_{this.fixtureId:N}";
            await this.StartExtensionContainer(
                () => this.SetupKurrentDbContainer(),
                this.TestNetworks,
                async (container, token) =>
                {
                    this.KurrentDbHttpPort = container.GetMappedPublicPort(DockerPorts.KurrentDbHttpDockerPort);
                    if (secure)
                        this.KurrentDbSecureHttpPort = this.KurrentDbHttpPort;
                    await this.DoEventStoreHealthCheck(token).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }

        await StartKurrentDb(true).ConfigureAwait(false);
        await StartKurrentDb(false).ConfigureAwait(false);
    }

    public KurrentDBClientSettings CreateEventStoreClientSettings(Boolean secureEventStore, TimeSpan? deadline = null, String userName = "admin", String password = "changeit")
    {
        String connectionString = secureEventStore switch
        {
            true => $"esdb://{userName}:{password}@127.0.0.1:{this.KurrentDbSecureHttpPort}?tls=true&tlsVerifyCert=false",
            _ => $"esdb://{userName}:{password}@127.0.0.1:{this.KurrentDbHttpPort}?tls=false"
        };

        KurrentDBClientSettings settings = KurrentDBClientSettings.Create(connectionString);
        settings.ConnectivitySettings.Insecure = secureEventStore switch
        {
            true => false,
            _ => true
        };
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
        return this.RunDockerCommand($"pause {this.KurrentDbContainerName}");
    }

    public Task UnpauseKurrentDbContainer()
    {
        return this.RunDockerCommand($"unpause {this.KurrentDbContainerName}");
    }

    public Task StopEventStoreContainer()
    {
        return this.RunDockerCommand($"stop -t 0 {this.KurrentDbContainerName}");
    }

    public Task StartKurrentDbContainer()
    {
        return this.RunDockerCommand($"start {this.KurrentDbContainerName}");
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
