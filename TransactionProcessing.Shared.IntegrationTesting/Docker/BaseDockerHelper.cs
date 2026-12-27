using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using KurrentDB.Client;
using Microsoft.Data.SqlClient;
using Shouldly;
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using TransactionProcessing.Shared.HealthChecks;
using TransactionProcessing.Shared.IntegrationTesting.TestContainers;
using TransactionProcessing.Shared.Logger;
using TransactionProcessing.Shared.Serialisation;
using TransactionProcessing.UnionResults;
using static TransactionProcessing.Shared.IntegrationTesting.Docker.ProjectionManager;


namespace TransactionProcessing.Shared.IntegrationTesting.Docker;

public abstract class BaseDockerHelper {
    public Dictionary<ContainerType, String> ContainerNames;
    public Dictionary<ContainerType, Int32> ContainerPorts;
    protected List<(DockerServices, IContainer)> Containers;
    protected Dictionary<ContainerType, (String imageName, Boolean useLatest)> ImageDetails;
    protected List<INetwork> TestNetworks;
    protected readonly IHealthCheckClient HealthCheckClient;
    protected System.Collections.Concurrent.ConcurrentDictionary<ContainerType, Int32> HostPorts = new();
    private readonly Object ContainerStateLock = new();
    protected readonly HashSet<IContainer> StoppedContainers = [];
    protected readonly HashSet<INetwork> DeletedNetworks = [];
    protected SqlServerTestRunFixture? SharedSql { get; }
    protected readonly ConcurrentDictionary<String, Byte> ScenarioDatabases = new(StringComparer.OrdinalIgnoreCase);
    protected Boolean UseSharedSql => this.SharedSql != null && (this.RequiredDockerServices & DockerServices.SqlServer) != 0;
    public Guid TestId;
    public ProjectionManager ProjectionManager;
    public ISubscriptionServiceClient SubscriptionServiceClient;
    
    public abstract Task CreateSubscriptions(CancellationToken cancellationToken);

    protected virtual async Task<Result> CreateSubscription(EndpointDefinition endpointDefinition, String indexName, String tag, CancellationToken cancellationToken) {
        if (endpointDefinition == null) {
            return Results.Fail("Endpoint definition must not be null");
        }

        if (this.SubscriptionServiceClient == null) {
            return Results.Fail("SubscriptionServiceClient needs initialised");
        }

        // Check if the endpoint exists already
        SubscriptionApiResponse<IReadOnlyCollection<EndpointDefinition>> existingEndpoints = await this.SubscriptionServiceClient.GetEndpointsAsync(cancellationToken);
        if (existingEndpoints.IsSuccessStatusCode == false) {
            return Results.Fail($"Error getting existing endpoints Status Code = {existingEndpoints.StatusCode}");
        }


        if (existingEndpoints.Value.SingleOrDefault(s => s.Url == endpointDefinition.Url) == null) {
            // Need to create a new endpoint here
            SubscriptionApiResponse<EndpointDefinition> result = await this.SubscriptionServiceClient.CreateEndpointAsync(endpointDefinition, cancellationToken);
            if (result.IsSuccessStatusCode == false)
                return Results.Fail($"Error creating endpoint name {endpointDefinition.Name} Status Code = {result.StatusCode}");
        }

        String subscriptionId = $"{indexName}_{endpointDefinition.Name}_{tag}";

        SubscriptionApiResponse<IReadOnlyCollection<SubscriptionDefinition>> subscriptionConfigList = await this.SubscriptionServiceClient.GetSubscriptionConfigurationsAsync(cancellationToken);

        if (!subscriptionConfigList.IsSuccessStatusCode)
            return Results.Fail($"Error getting subscription configurations Status Code = {subscriptionConfigList.StatusCode}");

        if (subscriptionConfigList.Value.SingleOrDefault(x => x.SubscriptionId == subscriptionId) == null) {
            SubscriptionConfigurationRequest subscriptionConfigurationRequest = new();
            subscriptionConfigurationRequest = subscriptionConfigurationRequest with {
                ContinueOnParked = true,
                CheckpointBatchSize = 100,
                EndpointUrl = endpointDefinition.Url,
                RetryDelaySeconds = 5,
                RetryMaxAttempts = 0,
                SecondaryIndexName = indexName,
                SoftDeleteParked = true,
                SubscriptionId = subscriptionId,
                Tag = tag,
                TimeoutSeconds = 30,
            };

            SubscriptionApiResponse<SubscriptionDefinition> result = await this.SubscriptionServiceClient.CreateSubscriptionConfigurationAsync(subscriptionConfigurationRequest, cancellationToken);
            if (result.IsSuccessStatusCode == false)
                return Results.Fail($"Error subscription configuration id {subscriptionConfigurationRequest.SubscriptionId} Status Code = {result.StatusCode}");
        }

        return Results.Ok();
    }

    protected BaseDockerHelper(SqlServerTestRunFixture? sharedSql = null) {
        this.SharedSql = sharedSql;
        this.ContainerNames = new Dictionary<ContainerType, String>();
        this.ContainerPorts = new Dictionary<ContainerType, Int32>();
        this.TestNetworks = [];
        this.Containers = [];
        
        this.SetImageDetails(ContainerType.SqlServer, ("mcr.microsoft.com/mssql/server:2025-latest", true));
        this.SetImageDetails(ContainerType.KurrentDb, ("kurrentplatform/kurrentdb:26.2.2", true));
        this.SetImageDetails(ContainerType.MessagingService, ("stuartferguson/messagingservice:master", true));
        this.SetImageDetails(ContainerType.SecurityService, ("stuartferguson/securityservice:master", true));
        this.SetImageDetails(ContainerType.CallbackHandler, ("stuartferguson/callbackhandler:master", true));
        this.SetImageDetails(ContainerType.TestHost, ("stuartferguson/testhosts:master", true));
        this.SetImageDetails(ContainerType.TransactionProcessor, ("stuartferguson/transactionprocessor:master", true));
        this.SetImageDetails(ContainerType.FileProcessor, ("stuartferguson/fileprocessor:master", true));
        this.SetImageDetails(ContainerType.TransactionProcessorAcl, ("stuartferguson/transactionprocessoracl:master", true));
        this.SetImageDetails(ContainerType.ConfigurationHost, ("stuartferguson/mobileconfiguration:master", true));
        this.SetImageDetails(ContainerType.ConfigurationService, ("stuartferguson/configurationservice:master", true));
        this.SetImageDetails(ContainerType.EstateManagementUI, ("stuartferguson/estatemanagementui:master", true));
        this.SetImageDetails(ContainerType.EstateReporting, ("stuartferguson/estatereportingapi:master", true));
        this.SetImageDetails(ContainerType.SubscriptionService, ("stuartferguson/subscriptionservice:master", true));

        var httpClient = new HttpClient(new SocketsHttpHandler {
                                                                   SslOptions = new SslClientAuthenticationOptions {
                                                                                                                       RemoteCertificateValidationCallback = (sender,
                                                                                                                                                              certificate,
                                                                                                                                                              chain,
                                                                                                                                                              errors) => true
                                                                                                                   }
                                                               });
        this.HealthCheckClient = new HealthCheckClient(httpClient);

    }

    protected virtual KurrentDBClientSettings ConfigureKurrentDbSettings(String username = "admin", String password = "changeit") {
        String connectionString = $"esdb://{username}:{password}@127.0.0.1:{this.HostPorts[ContainerType.KurrentDb]}";

        connectionString = $"{connectionString}?tls=false&tlsVerifyCert=false";

        return KurrentDBClientSettings.Create(connectionString);
    }

    public Int32? GetHostPort(ContainerType key) => this.HostPorts[key];

    public UnionResults.Result<(String imageName, Boolean useLatest)> GetImageDetails(ContainerType key) {
        KeyValuePair<ContainerType, (String imageName, Boolean useLatest)> details = this.ImageDetails.SingleOrDefault(c => c.Key == key);
        if (details.Equals(default(KeyValuePair<ContainerType, (String, Boolean)>))) {
            return new Error(ErrorType.Failure, $"No image details found for Container Type [{key}]");
        }

        return Results.Ok(details.Value);
    }

    protected (String imageName, Boolean useLatest) GetRequiredImageDetails(ContainerType key) {
        Result<(String imageName, Boolean useLatest)> result = this.GetImageDetails(key);
        if (result.Value is UnionResults.Success<(String imageName, Boolean useLatest)> success)
            return success.Value;

        throw new InvalidOperationException(result.GetErrors().FirstOrDefault()?.Message ?? "An uninitialized result has no outcome.");
    }
    
    public void SetHostPort(ContainerType containerType, IContainer startedContainer) {
        UInt16 GetPort(Int32 dockerPort) => startedContainer.GetMappedPublicPort(dockerPort);

        UInt16 portValue = containerType switch {
                               ContainerType.KurrentDb => GetPort(DockerPorts.KurrentDbHttpPort),
                               ContainerType.MessagingService => GetPort(DockerPorts.MessagingServicePort),
                               ContainerType.SecurityService => GetPort(DockerPorts.SecurityServicePort),
                               ContainerType.CallbackHandler => GetPort(DockerPorts.CallbackHandlerPort),
                               ContainerType.TestHost => GetPort(DockerPorts.TestHostPort),
                               ContainerType.TransactionProcessor => GetPort(DockerPorts.TransactionProcessorPort),
                               ContainerType.FileProcessor => GetPort(DockerPorts.FileProcessorPort),
                               ContainerType.TransactionProcessorAcl => GetPort(DockerPorts.TransactionProcessorAclPort),
                               ContainerType.ConfigurationHost => GetPort(DockerPorts.ConfigurationHostPort),
                               ContainerType.ConfigurationService => GetPort(DockerPorts.ConfigServicePort),
                               ContainerType.EstateManagementUI => GetPort(DockerPorts.EstateManagementUiPort),
                               ContainerType.EstateReporting => GetPort(DockerPorts.EstateReportingPort),
                               ContainerType.SubscriptionService => GetPort(DockerPorts.SubscriptionServicePort),
                               ContainerType.SqlServer => GetPort(DockerPorts.SqlServerPort),
                               _ => throw new InvalidOperationException($"No host port mapping exists for container type [{containerType}]")
                           };

        this.HostPorts[containerType] = portValue;
    }

    public void SetImageDetails(ContainerType key, (String imageName, Boolean useLatest) newDetails) {

        if (this.ImageDetails == null)
            this.ImageDetails = new Dictionary<ContainerType, (String imageName, Boolean useLatest)>();

        KeyValuePair<ContainerType, (String imageName, Boolean useLatest)> details = this.ImageDetails.SingleOrDefault(c => c.Key == key);
        if (!details.Equals(default(KeyValuePair<ContainerType, (String, Boolean)>))) {
            // Found so we can overwrite
            this.ImageDetails[key] = newDetails;
        }
        else {
            this.ImageDetails.Add(key, newDetails);
        }
    }

    protected IntegrationTestCertificate? IntegrationTestCertificate;

    public virtual async Task<INetwork> SetupTestNetwork(String networkName = null,
                                                         Boolean reuseIfExists = false) {
        networkName = String.IsNullOrEmpty(networkName) ? $"testnw{this.TestId:N}" : networkName;
        NetworkBuilder networkService = new NetworkBuilder().WithName(networkName).WithReuse(reuseIfExists).WithLabel("reuse-id", networkName);

        return networkService.Build();
    }

    protected virtual IReadOnlyList<IReadOnlyList<DockerServices>> GetStartupGroups() {
        List<IReadOnlyList<DockerServices>> startupGroups = [
                                                                [DockerServices.SqlServer],
                                                                [DockerServices.ConfigurationService],
                                                                [DockerServices.KurrentDb],
                                                                [DockerServices.SubscriptionService],
                                                                [
                                                                    DockerServices.MessagingService,
                                                                    DockerServices.SecurityService,
                                                                    DockerServices.CallbackHandler,
                                                                    DockerServices.TestHost,
                                                                    DockerServices.TransactionProcessor,
                                                                    DockerServices.FileProcessor,
                                                                    DockerServices.TransactionProcessorAcl,
                                                                    DockerServices.ConfigurationHost,
                                                                    DockerServices.EstateReporting
                                                                ],
                                                                [
                                                                    DockerServices.EstateManagementUI,
                                                                ]
                                                            ];

        return startupGroups;
    }

    public virtual void SetupContainerNames() {
        // Setup the container names
        this.ContainerNames.Add(ContainerType.SqlServer, this.UseSharedSql ? this.SharedSql!.ContainerName : $"sqlserver{this.TestId:N}");
        this.ContainerNames.Add(ContainerType.KurrentDb, $"kurrentdb{this.TestId:N}");
        this.ContainerNames.Add(ContainerType.SecurityService, $"securityservice{this.TestId:N}");
        this.ContainerNames.Add(ContainerType.TestHost, $"testhosts{this.TestId:N}");
        this.ContainerNames.Add(ContainerType.CallbackHandler, $"callbackhandler{this.TestId:N}");
        this.ContainerNames.Add(ContainerType.FileProcessor, $"fileprocessor{this.TestId:N}");
        this.ContainerNames.Add(ContainerType.MessagingService, $"messaging{this.TestId:N}");
        this.ContainerNames.Add(ContainerType.TransactionProcessor, $"transaction{this.TestId:N}");
        this.ContainerNames.Add(ContainerType.TransactionProcessorAcl, $"transactionacl{this.TestId:N}");
        this.ContainerNames.Add(ContainerType.ConfigurationHost, $"mobileconfighost{this.TestId:N}");
        this.ContainerNames.Add(ContainerType.ConfigurationService, $"configservice{this.TestId:N}");
        this.ContainerNames.Add(ContainerType.EstateManagementUI, $"estateadministrationui{this.TestId:N}");
        this.ContainerNames.Add(ContainerType.EstateReporting, $"estatereporting{this.TestId:N}");
        this.ContainerNames.Add(ContainerType.SubscriptionService, $"subscriptionservice{this.TestId:N}");
    }

    public abstract Task StartContainersForScenarioRun(String scenarioName,
                                                       DockerServices dockerServices,
                                                       CancellationToken cancellationToken);

    public abstract Task StopContainersForScenarioRun(DockerServices sharedDockerServices);

    public DockerServices RequiredDockerServices;

    public String ScenarioName;

    protected String HostTraceFolder;

    public ILogger Logger;

    protected (String clientId, String clientSecret) ClientDetails;

    public (String usename, String password) SqlCredentials = ("sa", "thisisalongpassword123!");

    public void Trace(String traceMessage) {
        if (this.Logger.IsInitialised) {
            this.Logger.LogInformation($"{this.TestId}|{this.ScenarioName}|{traceMessage}");
        }
    }

    protected static Boolean RequiresConfigurationServiceAddress(DockerServices service) => service != DockerServices.KurrentDb && service != DockerServices.SqlServer;

    protected async Task<IContainer> StartContainer(Func<ContainerBuilder> buildContainerFunc,
                                                    List<INetwork> networkServices,
                                                    DockerServices dockerService,
                                                    CancellationToken cancellationToken) {
        if ((this.RequiredDockerServices & dockerService) != dockerService) {
            return default;
        }

        IContainer builtContainer = default;
        Boolean containerStarted = false;

        try {

            await Retry.For(async cancellationToken => {
                containerStarted = false;
                ContainerBuilder containerBuilder = buildContainerFunc();
                if (RequiresConfigurationServiceAddress(dockerService)) {

                    String containerName = this.ContainerNames[ContainerType.ConfigurationService];

                    containerBuilder = containerBuilder.WithEnvironment("CONFIG_SERVICE_URL", $"https://{containerName}:{DockerPorts.ConfigServicePort}");
                }

                foreach (INetwork networkService in networkServices) {
                    containerBuilder = containerBuilder.WithNetwork(networkService);
                }

                builtContainer = containerBuilder.Build();
                try {
                    await builtContainer.StartAsync(cancellationToken);
                    containerStarted = true;

                    lock (this.ContainerStateLock)
                        this.Containers.Add((dockerService, builtContainer));
                }
                catch {
                    await this.CaptureContainerLogs(builtContainer, cancellationToken);
                    await builtContainer.DisposeAsync();
                    throw;
                }
            }, cancellationToken);

            this.Trace($"{dockerService} Container Started");

            //  Do a health check here
            ContainerType type = dockerService switch {
                DockerServices.CallbackHandler => ContainerType.CallbackHandler,
                DockerServices.MessagingService => ContainerType.MessagingService,
                DockerServices.SecurityService => ContainerType.SecurityService,
                DockerServices.FileProcessor => ContainerType.FileProcessor,
                DockerServices.TestHost => ContainerType.TestHost,
                DockerServices.TransactionProcessor => ContainerType.TransactionProcessor,
                DockerServices.TransactionProcessorAcl => ContainerType.TransactionProcessorAcl,
                DockerServices.KurrentDb => ContainerType.KurrentDb,
                DockerServices.SqlServer => ContainerType.SqlServer,
                DockerServices.ConfigurationHost => ContainerType.ConfigurationHost,
                DockerServices.ConfigurationService => ContainerType.ConfigurationService,
                DockerServices.EstateManagementUI => ContainerType.EstateManagementUI,
                DockerServices.EstateReporting => ContainerType.EstateReporting,
                DockerServices.SubscriptionService => ContainerType.SubscriptionService,
                _ => ContainerType.NotSet
            };

            this.SetHostPort(type, builtContainer);
        
            switch (type) {
                case ContainerType.KurrentDb:
                    await this.DoKurrentDbHealthCheck(cancellationToken);
                    break;
                case ContainerType.SqlServer:
                    await DoSqlServerHealthCheck(builtContainer, cancellationToken);
                    break;
                default:
                    await this.DoHealthCheck(type, cancellationToken);
                    break;
            }
        

            this.Trace($"Container [{buildContainerFunc.Method.Name}] started");

            return builtContainer;
        }
        catch (Exception ex) {
            if (builtContainer is not null && containerStarted) {
                await this.CaptureContainerLogs(builtContainer, cancellationToken);
            }

            this.Error($"Error starting container [{buildContainerFunc.Method.Name}]", ex);
            throw;
        }
    }

    

    protected virtual async Task CaptureContainerLogs(IContainer container,
                                                      CancellationToken cancellationToken) {
        try {
            (String stdout, String stderr) logs = await container.GetLogsAsync(DateTime.UtcNow.AddMinutes(-5),
                DateTime.UtcNow,
                timestampsEnabled: true,
                cancellationToken).ConfigureAwait(false);

            if (String.IsNullOrWhiteSpace(logs.stdout) == false) {
                this.Trace($"Container [{container.Name}] stdout:\n{logs.stdout}");
            }

            if (String.IsNullOrWhiteSpace(logs.stderr) == false) {
                this.Trace($"Container [{container.Name}] stderr:\n{logs.stderr}");
            }
        }
        catch (Exception logException) {
            this.Trace($"Unable to capture logs for container: {logException.Message}");
        }
    }

    protected void Error(String message, Exception ex) {
        if (this.Logger.IsInitialised) {
            this.Logger.LogError($"{this.TestId}|{message}", ex);
        }
    }

    protected async Task SeedConfigurationService(CancellationToken cancellationToken) {
        String seedFile = Path.Combine(AppContext.BaseDirectory, "Sql", "ConfigurationServiceSeed.sql");
        if (!File.Exists(seedFile)) {
            throw new FileNotFoundException("Configuration Service seed SQL file was not copied to the integration test output directory.", seedFile);
        }

        String databaseName = $"ConfigurationService-{this.TestId}";
        var sqlPort = this.HostPorts[ContainerType.SqlServer];

        SqlConnectionStringBuilder connectionString = new(this.SetConnectionString(databaseName)) { DataSource = $"127.0.0.1,{sqlPort}" };

        String sql = await File.ReadAllTextAsync(seedFile, cancellationToken).ConfigureAwait(false);
        if (this.UseSharedSql) {
            // Seed documents contain SQL connection strings with fixed database names.
            sql = this.RewriteSeedDatabaseNames(sql);
        }
        String[] batches = Regex.Split(
            sql,
            @"^\s*GO\s*(?:--.*)?$",
            RegexOptions.Multiline | RegexOptions.IgnoreCase,
            TimeSpan.FromSeconds(2));
        await using SqlConnection connection = new(connectionString.ConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using SqlTransaction transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        try {
            foreach (String batch in batches.Where(batch => !String.IsNullOrWhiteSpace(batch))) {
                await using SqlCommand command = new(batch, connection, transaction);
                command.CommandTimeout = 120;
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            this.Trace("Configuration Service test seed SQL completed");
        }
        catch {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    protected async Task DoHealthCheck(ContainerType containerType,
                                       CancellationToken cancellationToken) {
        (String, Int32) containerDetails = containerType switch {
            ContainerType.CallbackHandler => ("https", this.HostPorts[containerType]),
            ContainerType.FileProcessor => ("https", this.HostPorts[containerType]),
            ContainerType.MessagingService => ("https", this.HostPorts[containerType]),
            ContainerType.TestHost => ("https", this.HostPorts[containerType]),
            ContainerType.TransactionProcessor => ("https", this.HostPorts[containerType]),
            ContainerType.SecurityService => ("https", this.HostPorts[containerType]),
            ContainerType.TransactionProcessorAcl => ("https", this.HostPorts[containerType]),
            ContainerType.ConfigurationHost => ("https", this.HostPorts[containerType]),
            ContainerType.ConfigurationService => ("https", this.HostPorts[containerType]),
            ContainerType.EstateManagementUI => ("https", this.HostPorts[containerType]),
            ContainerType.EstateReporting => ("https", this.HostPorts[containerType]),
            _ => (null, 0)
        };

        if (containerDetails.Item1 == null)
            return;

        String healthCheckUri = $"{containerDetails.Item1}://127.0.0.1:{containerDetails.Item2}/healthui";

        await Retry.For(async cancellationToken => {
            cancellationToken.ThrowIfCancellationRequested();
            this.Trace($"About to do health check for {containerType} at [{healthCheckUri}]");

            UnionResults.Result<String> healthCheckResult;
            try {
                healthCheckResult = await this.HealthCheckClient.PerformHealthCheck(
                    containerDetails.Item1,
                    "127.0.0.1",
                    containerDetails.Item2,
                    cancellationToken);
            }
            catch (HttpRequestException exception) {
                this.Trace($"Health check request for {containerType} at [{healthCheckUri}] failed: {exception}");
                throw new InvalidOperationException(
                    $"Health check request for {containerType} at [{healthCheckUri}] failed: {exception.Message}",
                    exception);
            }

            if (healthCheckResult.Value is UnionResults.Success<String> success) {
                String healthCheckBody = success.Value;
                HealthChecks.HealthCheckResult result = StringSerialiser.Deserialise<HealthCheckResult>(healthCheckBody, new SerialiserOptions(SerialiserPropertyFormat.CamelCase));

                this.Trace($"health check complete for {containerType} result is [{healthCheckBody}]");

                result.Status.ShouldBe(nameof(HealthCheckStatus.Healthy), $"Service Type: {containerType} Details {healthCheckBody}");
                this.Trace($"health check complete for {containerType}");
            }
            else {
                String message = healthCheckResult.GetErrors().FirstOrDefault()?.Message ?? "An uninitialized result has no outcome.";
                this.Trace($"Health check failed for {containerType} at [{healthCheckUri}]: {message}");
                throw new InvalidOperationException($"Health check failed for {containerType} [{message}]");
            }
        }, cancellationToken, TimeSpan.FromMinutes(3), TimeSpan.FromSeconds(20));
    }

    protected async Task DoSqlServerHealthCheck(IContainer containerService,
                                                CancellationToken cancellationToken) {
        // Try opening a connection
        const int maxRetries = 10;
        bool connected = false;

        for (int attempt = 1; attempt <= maxRetries; attempt++) {
            try {
                this.Trace($"Connection attempt {attempt}");

                CheckSqlConnection(containerService);
                connected = true;
                break;
            }
            catch (SqlException ex) {
                this.Logger.LogError(ex);

                if (attempt < maxRetries) {
                    await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
                }
            }
        }

        if (!connected) {
            throw new ApplicationException($"Database container not started after {maxRetries} attempts");
        }
    }

    private String SqlTestConnectionString;

    private string RedactConnectionString(string connString) {
        if (string.IsNullOrEmpty(connString))
            return connString;
        // Regex to match password=...; (case-insensitive)
        return System.Text.RegularExpressions.Regex.Replace(
            connString,
            @"(password\s*=\s*)([^;]*)(;?)",
            "$1[REDACTED]$3",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase,
            TimeSpan.FromSeconds(1)
        );
    }

    protected virtual String SetConnectionString(String databaseName, Boolean isSecure = false) {
        databaseName = this.GetScenarioDatabaseName(databaseName);
        String encryptValue = String.Empty;
        if (!isSecure) {
            encryptValue = ";Encrypt=False";
        }

        String sqlServerContainerName = this.ContainerNames[ContainerType.SqlServer];
        
        String connectionString = $"server={sqlServerContainerName},1433;user id={this.SqlCredentials.usename};password={this.SqlCredentials.password};database={databaseName}{encryptValue}";

        return connectionString;
    }

    private String GetScenarioDatabaseName(String databaseName) {
        if (!this.UseSharedSql || String.Equals(databaseName, "master", StringComparison.OrdinalIgnoreCase))
            return databaseName;

        String suffix = $"-{this.TestId}";
        String name = databaseName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? databaseName : databaseName + suffix;
        if (name.Length > 128)
            throw new InvalidOperationException("Scenario database name exceeds SQL Server's 128 character limit.");
        this.ScenarioDatabases.TryAdd(name, 0);
        return name;
    }

    protected String RewriteSeedDatabaseNames(String sql) {
        if (!this.UseSharedSql)
            return sql;

        return Regex.Replace(sql, @"(?i)(\b(?:database|initial catalog)\s*=\s*)([a-z0-9_-]+)",
            match => match.Groups[1].Value + this.GetScenarioDatabaseName(match.Groups[2].Value),
            RegexOptions.None, TimeSpan.FromSeconds(2));
    }

    protected void CheckSqlConnection(IContainer databaseServerContainer) {
        // Try opening a connection
        this.Trace("About to SQL Server Container is running");
        if (String.IsNullOrEmpty(this.SqlTestConnectionString)) {
            UInt16 sqlServerEndpoint = databaseServerContainer.GetMappedPublicPort("1433");

            String server = "127.0.0.1";
            String database = "master";
            String user = this.SqlCredentials.usename;
            String password = this.SqlCredentials.password;
            String port = sqlServerEndpoint.ToString();

            this.SqlTestConnectionString =  $"server={server},{port};user id={user}; password={password}; database={database};Encrypt=False";
            this.Trace($"Connection String {RedactConnectionString(this.SqlTestConnectionString)}");
        }

        SqlConnection connection = new(this.SqlTestConnectionString);
        try {
            connection.Open();

            SqlCommand command = connection.CreateCommand();
            command.CommandText = "SELECT 1;";
            command.Prepare();
            command.ExecuteNonQuery();

            this.Trace("Connection Opened");

            connection.Close();
            this.Trace("SQL Server Container Running");
        }
        catch (SqlException) {
            if (connection.State == ConnectionState.Open) {
                connection.Close();
            }
            throw;
        }
    }

    protected readonly HttpClient KurrentDbHealthCheckClient = CreateKurrentDbHealthCheckClient();

    private static HttpClient CreateKurrentDbHealthCheckClient() {
        HttpClientHandler httpClientHandler = new() {
                                                        ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => true
                                                    };

        HttpClient client = new(httpClientHandler);
        String authenticationString = "admin:changeit";
        String base64EncodedAuthenticationString = Convert.ToBase64String(Encoding.UTF8.GetBytes(authenticationString));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", base64EncodedAuthenticationString);
        return client;
    }

    protected async Task DoKurrentDbHealthCheck(CancellationToken cancellationToken) {
        String scheme = "http";
        this.Trace("About to do kurrent db ping");

        var kurrentDbPort = this.HostPorts[ContainerType.KurrentDb];

        await Retry.For(async cancellationToken => {
            
            cancellationToken.ThrowIfCancellationRequested();
            
            String url = $"{scheme}://127.0.0.1:{kurrentDbPort}/ping";

                using HttpResponseMessage pingResponse = await KurrentDbHealthCheckClient.GetAsync(url, cancellationToken).ConfigureAwait(false);
                pingResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            },
            cancellationToken,
            TimeSpan.FromSeconds(300),
            TimeSpan.FromSeconds(30)).ConfigureAwait(false);

        this.Trace("About to do kurrent db info");

        await Retry.For(async cancellationToken => {
            cancellationToken.ThrowIfCancellationRequested();
            String url = $"{scheme}://127.0.0.1:{kurrentDbPort}/info";

            using HttpResponseMessage infoResponse = await KurrentDbHealthCheckClient.GetAsync(url, cancellationToken).ConfigureAwait(false);

            infoResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            String infoData = await infoResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            this.Trace(infoData);
        }, cancellationToken);
    }

    protected virtual String GenerateKurrentDbConnectionString(String userName = "admin", String password = "changeit") {

        String containerName = this.ContainerNames[ContainerType.KurrentDb];

        String eventStoreAddress = $"esdb://{userName}:{password}@{containerName}:{DockerPorts.KurrentDbHttpPort}?tls=false";

        return eventStoreAddress;
    }

    public virtual Dictionary<String, String> GetCommonEnvironmentVariables() {
        Int32 securityServicePort = DockerPorts.SecurityServicePort;
        String securityServiceContainerName = this.ContainerNames[ContainerType.SecurityService];
        String messagingServiceContainerName = this.ContainerNames[ContainerType.MessagingService];
        String transactionProcessorContainerName = this.ContainerNames[ContainerType.TransactionProcessor];
        String fileProcessorContainerName = this.ContainerNames[ContainerType.FileProcessor];

        Dictionary<String, String> result = new();
        result.Add("EventStoreSettings:ConnectionString", this.GenerateKurrentDbConnectionString());
        result.Add("AppSettings:InternalSubscriptionService", "false");

        result.Add("AppSettings:SecurityService", $"https://{securityServiceContainerName}:{securityServicePort}");
        result.Add("SecurityConfiguration:Authority", $"https://{securityServiceContainerName}:{securityServicePort}");
        result.Add("AppSettings:ClientId", this.ClientDetails.clientId);
        result.Add("AppSettings:ClientSecret", this.ClientDetails.clientSecret);

        result.Add("AppSettings:MessagingServiceApi", $"https://{messagingServiceContainerName}:{DockerPorts.MessagingServicePort}");
        result.Add("AppSettings:TransactionProcessorApi", $"https://{transactionProcessorContainerName}:{DockerPorts.TransactionProcessorPort}");
        result.Add("AppSettings:FileProcessorApi", $"https://{fileProcessorContainerName}:{DockerPorts.FileProcessorPort}");

        result.Add("AppSettings:HealthCheck", this.SetConnectionString("master"));

        result.Add("EventStoreSettings:Insecure", "true");
        
        result.Add("Logging:LogLevel:Microsoft", "Information");
        result.Add("Logging:LogLevel:Default", "Information");
        result.Add("Logging:EventLog:LogLevel", "Default=None");

        return result;
    }

    public Dictionary<ContainerType, Dictionary<String, String>> AdditionalVariables = new();

    public virtual Dictionary<String, String> GetAdditionalVariables(ContainerType containerType) {
        Dictionary<String, String> result = new();

        Dictionary<String, String>? additional = this.AdditionalVariables.SingleOrDefault(a => a.Key == containerType).Value;
        if (additional != null) {
            foreach (KeyValuePair<String, String> item in additional) {
                result.Add(item.Key, item.Value);
            }
        }

        (String serviceId, String name) healthData = containerType switch {
                                                         ContainerType.CallbackHandler => ("callback-handler", "Callback Handler"),
                                                         ContainerType.MessagingService => ("messaging-service", "Messaging Service"),
                                                         ContainerType.SecurityService => ("security-service", "Security Service"),
                                                         ContainerType.TestHost => ("test-hosts", "Test Hosts"),
                                                         ContainerType.TransactionProcessor => ("transaction-processor", "Transaction Processor"),
                                                         ContainerType.FileProcessor => ("file-processor", "File Processor"),
                                                         ContainerType.TransactionProcessorAcl => ("transaction-processor-acl", "Transaction Processor ACL"),
                                                         ContainerType.ConfigurationHost => ("mobile-configuration", "Mobile Configuration"),
                                                         ContainerType.ConfigurationService => ("configuration-service", "Configuration Service"),
                                                         ContainerType.EstateManagementUI => ("estate-management-ui", "Estate Management UI"),
                                                         ContainerType.EstateReporting => ("estate-reporting-api", "Estate Reporting"),
                                                         _ => default((String, String))
                                                     };
        if (healthData != default) {
            result.Add("HealthMonitoring:Service:ServiceId", healthData.serviceId);
            result.Add("HealthMonitoring:Service:Name", healthData.name);
        }

        if (containerType == ContainerType.ConfigurationService) {
            this.AddConfigurationServiceVariables(result);
        }

        if (containerType == ContainerType.SubscriptionService) {
            result.Add("ConnectionStrings:KurrentDb", this.GenerateKurrentDbConnectionString());
            result.Add("ConnectionStrings:SubscriptionService", this.SetConnectionString($"SubscriptionService-{this.TestId}"));
        }

        if (containerType == ContainerType.SecurityService) {
            result.Add("ServiceOptions:PublicOrigin", $"https://{this.ContainerNames[ContainerType.SecurityService]}:{DockerPorts.SecurityServicePort}");
            result.Add("ServiceOptions:IssuerUrl", $"https://{this.ContainerNames[ContainerType.SecurityService]}:{DockerPorts.SecurityServicePort}");
            result.Add("ServiceOptions:PasswordOptions:RequiredLength", "6");
            result.Add("ServiceOptions:PasswordOptions:RequireDigit", "false");
            result.Add("ServiceOptions:PasswordOptions:RequireUpperCase", "false");
            result.Add("ServiceOptions:UserOptions:RequireUniqueEmail", "false");
            result.Add("ServiceOptions:UserOptions:UseProvidedPasswordForEmailUsers", "true");
            result.Add("ServiceOptions:SignInOptions:RequireConfirmedEmail", "false");
            result.Add("ServiceOptions:ManagementBootstrap:Enabled", "true");
            result.Add("ServiceOptions:ManagementBootstrap:ClientId", "management-bootstrap");
            result.Add("ServiceOptions:ManagementBootstrap:ClientSecret", "management-bootstrap-secret");
            result.Add("ServiceOptions:OAuth:LegacyGrantTypeClients:password:0", "merchantClient");
            result.Add("ServiceOptions:OAuth:LegacyGrantTypeClients:hybrid:0", "testclient2");
            result.Add("ServiceOptions:OAuth:LegacyGrantTypeClients:password:1", "estateClient");
            result.Add("ServiceOptions:OAuth:LegacyGrantTypeClients:password:2", "redemptionClient");
            result.Add("ServiceOptions:OAuth:EnableLegacyGrantTypes", "true");
            result.Add("ConnectionStrings:PersistedGrantDbContext", this.SetConnectionString($"PersistedGrantStore-{this.TestId}"));
            result.Add("ConnectionStrings:ConfigurationDbContext", this.SetConnectionString($"Configuration-{this.TestId}"));
            result.Add("ConnectionStrings:AuthenticationDbContext", this.SetConnectionString($"Authentication-{this.TestId}"));
        }

        if (containerType == ContainerType.ConfigurationHost) {
            result.Add("ConnectionStrings:ConfigurationDatabase", this.SetConnectionString($"MobileConfigHost-{this.TestId}"));
        }

        if (containerType == ContainerType.TestHost) {
            result.Add("ConnectionStrings:TestBankReadModel", this.SetConnectionString("TestBankReadModel"));
            result.Add("ConnectionStrings:PataPawaReadModel", this.SetConnectionString("PataPawaReadModel"));
        }

        if (containerType == ContainerType.TransactionProcessor) {
            result.Add("AppSettings:SubscriptionFilter", "TransactionProcessor");
            result.Add("OperatorConfiguration:Safaricom:Url", $"https://{this.ContainerNames[ContainerType.TestHost]}:{DockerPorts.TestHostPort}/api/safaricom");
            result.Add($"OperatorConfiguration:PataPawaPostPay:Url", $"https://{this.ContainerNames[ContainerType.TestHost]}:{DockerPorts.TestHostPort}/PataPawaPostPayService/basichttp");
            result.Add($"OperatorConfiguration:PataPawaPrePay:Url", $"https://{this.ContainerNames[ContainerType.TestHost]}:{DockerPorts.TestHostPort}/api/patapawaprepay");
            result.Add($"OperatorConfiguration:AgencyBanking:Url", $"https://{this.ContainerNames[ContainerType.TestHost]}:{DockerPorts.TestHostPort}/api/agencybanking");
            result.Add("ConnectionStrings:TransactionProcessorReadModel", this.SetConnectionString("TransactionProcessorReadModel"));
        }

        if (containerType == ContainerType.FileProcessor) {
            String ciEnvVar = Environment.GetEnvironmentVariable("CI");
            Boolean isCi = !String.IsNullOrEmpty(ciEnvVar) && String.Compare(ciEnvVar, Boolean.TrueString, StringComparison.InvariantCultureIgnoreCase) == 0;

            result.Add("ConnectionStrings:TransactionProcessorReadModel", this.SetConnectionString("TransactionProcessorReadModel"));

            String bulkFilesRoot = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? (isCi ? @"C:\Users\runneradmin\txnproc\bulkfiles" : @"C:\home\txnproc\bulkfiles")
                : (isCi ? "/home/runner/bulkfiles" : "/home/txnproc/bulkfiles");

            result.Add("AppSettings:TemporaryFileLocation", Path.Combine(bulkFilesRoot, "temporary"));
            result.Add("AppSettings:FileProfiles:0:ListeningDirectory", Path.Combine(bulkFilesRoot, "safaricom"));
            result.Add("AppSettings:FileProfiles:1:ListeningDirectory", Path.Combine(bulkFilesRoot, "voucher"));
        }

        if (containerType == ContainerType.EstateManagementUI) {
            result.Add("AppSettings:Authority", $"https://{this.ContainerNames[ContainerType.SecurityService]}:0"); // The port is set to 0 to stop defaulting to 443
            result.Add("AppSettings:SecurityServiceLocalPort", $"{DockerPorts.SecurityServicePort}");
            result.Add("AppSettings:SecurityServicePort", $"{this.HostPorts[ContainerType.SecurityService]}");
            result.Add("AppSettings:IsIntegrationTest", "true");
            result.Add("EstateManagementScope", "estateManagement");
            result.Add($"AppSettings:ClientId", "estateUIClient");
            result.Add($"AppSettings:ClientSecret", "Secret1");
            result.Add($"AppSettings:BackEndClientId", "serviceClient");
            result.Add($"AppSettings:BackEndClientSecret", "Secret1");
            result.Add($"DataReloadConfig:DefaultInSeconds", "1");
            result.Add("AppSettings:EstateReportingApi", $"https://{this.ContainerNames[ContainerType.EstateReporting]}:{DockerPorts.EstateReportingPort}");
            result.Add("ConnectionStrings:TransactionProcessorReadModel", this.SetConnectionString("TransactionProcessorReadModel"));
        }

        if (containerType == ContainerType.TransactionProcessorAcl){
            result.Add("AppSettings:EstateReportingApi", $"https://{this.ContainerNames[ContainerType.EstateReporting]}:{DockerPorts.EstateReportingPort}");
        }

        if (containerType == ContainerType.EstateReporting) {
            result.Add("ConnectionStrings:TransactionProcessorReadModel", this.SetConnectionString("TransactionProcessorReadModel"));
        }

        return result;
    }

    private void AddConfigurationServiceVariables(Dictionary<String, String> result) {
        result.Add("ConnectionStrings:ConfigurationService", this.SetConnectionString($"ConfigurationService-{this.TestId}"));
        result.Add("Bootstrap:AdminUsername", Environment.GetEnvironmentVariable("CONFIG_ADMIN_USERNAME") ?? "integration-admin");
        result.Add("Bootstrap:AdminPassword", Environment.GetEnvironmentVariable("CONFIG_ADMIN_PASSWORD") ?? "integration-test-password");
        result.Add("ConfigurationTransform:FileProcessorContainerName", this.ContainerNames[ContainerType.FileProcessor]);
        result.Add("ConfigurationTransform:SecurityServiceContainerName", this.ContainerNames[ContainerType.SecurityService]);
        result.Add("ConfigurationTransform:MessagingServiceContainerName", this.ContainerNames[ContainerType.MessagingService]);
        result.Add("ConfigurationTransform:TransactionProcessorContainerName", this.ContainerNames[ContainerType.TransactionProcessor]);
        result.Add("ConfigurationTransform:EstateReportingContainerName", this.ContainerNames[ContainerType.EstateReporting]);
        result.Add("ConfigurationTransform:SqlServerContainerName", this.ContainerNames[ContainerType.SqlServer]);
        result.Add("ConfigurationTransform:KurrentDbContainerName", this.ContainerNames[ContainerType.KurrentDb]);
        result.Add("ConfigurationTransform:TestHostContainerName", this.ContainerNames[ContainerType.TestHost]);
        result.Add("ConfigurationTransform:SqlUsername", this.SqlCredentials.usename);
        result.Add("ConfigurationTransform:SqlPassword", this.SqlCredentials.password);
    }
}

public abstract class NewDockerHelper : BaseDockerHelper {
    protected NewDockerHelper(SqlServerTestRunFixture? sharedSql = null) : base(sharedSql) {
        StringSerialiser.Initialise(new SystemTextJsonSerializer(new System.Text.Json.JsonSerializerOptions()));
    }

    public override async Task CreateSubscriptions(CancellationToken cancellationToken) {

        EndpointDefinition transactionProcessorEndpoint = new EndpointDefinition("Transaction Processor", $"https://{this.ContainerNames[ContainerType.TransactionProcessor]}:5002/api/domainevents", IgnoreSslErrors: true);
        EndpointDefinition fileProcessorEndpoint = new EndpointDefinition("File Processor", $"https://{this.ContainerNames[ContainerType.FileProcessor]}:5009/api/domainevents", IgnoreSslErrors: true);
        EndpointDefinition messagingServiceEndpoint = new EndpointDefinition("Messaging Service", $"https://{this.ContainerNames[ContainerType.MessagingService]}:5006/api/domainevents", IgnoreSslErrors: true);
        List<EndpointDefinition> endpointDefinitions = [transactionProcessorEndpoint, fileProcessorEndpoint, messagingServiceEndpoint];

        // Now create any secondary indexes
        String merchantBalanceArchiveIndexName = "merchant-balance-archive-events";

        List<(String IndexName, String endpointName, String tag)> subscriptions = [
                                                                                      ("$idx-ce-EstateAggregate", "Transaction Processor", "Main"),
                                                                                      ("$idx-ce-TransactionAggregate", "Transaction Processor", "Main"),
                                                                                      ("$idx-ce-SettlementAggregate", "Transaction Processor", "Main"),
                                                                                      ("$idx-ce-VoucherAggregate", "Transaction Processor", "Main"),
                                                                                      ("$idx-ce-FloatAggregate", "Transaction Processor", "Main"),
                                                                                      ("$idx-ce-MerchantStatementAggregate", "Transaction Processor", "Main"),
                                                                                      ("$idx-ce-SettlementAggregate", "Transaction Processor", "Main"),
                                                                                      ("$idx-ce-ContractAggregate", "Transaction Processor", "Main"),
                                                                                      ("$idx-ce-MerchantAggregate", "Transaction Processor", "Main"),
                                                                                      ("$idx-ce-CallbackMessageAggregate", "Transaction Processor", "Main"),
                                                                                      ("$idx-ce-ReconciliationAggregate", "Transaction Processor", "Main"),
                                                                                      ("$idx-ce-FileAggregate", "Transaction Processor", "Main"),
                                                                                      ("$idx-ce-FileImportLogAggregate", "Transaction Processor", "Main"),
                                                                                      ("$idx-ce-OperatorAggregate", "Transaction Processor", "Main"),

                                                                                      ("$idx-ce-TransactionAggregate", "Transaction Processor", "Domain"),
                                                                                      ("$idx-ce-SettlementAggregate", "Transaction Processor", "Domain"),
                                                                                      ("$idx-ce-FloatAggregate", "Transaction Processor", "Domain"),
                                                                                      ("$idx-ce-MerchantStatementForDateAggregate", "Transaction Processor", "Domain"),

                                                                                      ("$idx-ce-EstateAggregate", "Transaction Processor", "Ordered"),
                                                                                      ("$idx-ce-SettlementAggregate", "Transaction Processor", "Ordered"),
                                                                                      ("$idx-ce-VoucherAggregate", "Transaction Processor", "Ordered"),
                                                                                      ("$idx-ce-TransactionAggregate", "Transaction Processor", "Ordered"),
                                                                                      ("$idx-ce-MerchantStatementAggregate", "Transaction Processor", "Ordered"),
                                                                                      ($"$idx-user-{merchantBalanceArchiveIndexName}", "Transaction Processor", "Ordered"),

                                                                                      ("$idx-ce-FileAggregate", "File Processor", "Main"),
                                                                                      ("$idx-ce-FileImportLogAggregate", "File Processor", "Main"),

                                                                                      ("$idx-ce-EmailAggregate", "Messaging Service", "Main"),
                                                                                      ("$idx-ce-SMSAggregate", "Messaging Service", "Main"),
                                                                                  ];

        foreach ((String IndexName, String endpointName, String tag) subscription in subscriptions) {
            var endpoint = endpointDefinitions.SingleOrDefault(e => e.Name == subscription.endpointName);
            Result result = await this.CreateSubscription(endpoint, subscription.IndexName, subscription.tag, cancellationToken);
            if (!result.IsSuccess())
                throw new InvalidOperationException(result.GetErrorMessage() ?? "Subscription creation failed.");
        }
    }


    public override async  Task StartContainersForScenarioRun(String scenarioName, DockerServices dockerServices, CancellationToken cancellationToken) {

        cancellationToken.ThrowIfCancellationRequested();

        try {

            this.IntegrationTestCertificate = IntegrationTestCertificate.Create();

            this.RequiredDockerServices = dockerServices;

            this.SetHostTraceFolder(scenarioName);

            this.TestId = Guid.NewGuid();

            this.Trace($"Test Id is {this.TestId}");

            this.SetupContainerNames();

            this.ClientDetails = ("serviceClient", "Secret1");

            List<INetwork> startupNetworks;
            if (this.UseSharedSql) {
                SqlServerTestRunFixture sharedSql = this.SharedSql!;
                this.SqlCredentials = (sharedSql.UserName, sharedSql.Password);
                this.HostPorts[ContainerType.SqlServer] = sharedSql.MappedPort;
                // The fixture owns this network and the SQL container.
                startupNetworks = [sharedSql.Network];
            }
            else {
                INetwork testNetwork = await this.SetupTestNetwork();
                this.TestNetworks.Add(testNetwork);
                startupNetworks = this.TestNetworks;
            }

            Func<ContainerBuilder> ContainerSetupFunction(DockerServices service) =>
                service switch {
                    DockerServices.SqlServer => this.ConfigureSqlContainer,
                    DockerServices.KurrentDb => this.ConfigureKurrentDbContainer,
                    DockerServices.MessagingService => this.ConfigureMessagingServiceContainer,
                    DockerServices.SecurityService => this.ConfigureSecurityServiceContainer,
                    DockerServices.CallbackHandler => this.ConfigureCallbackHandlerContainer,
                    DockerServices.TestHost => this.ConfigureTestHostContainer,
                    DockerServices.TransactionProcessor => this.ConfigureTransactionProcessorContainer,
                    DockerServices.FileProcessor => this.ConfigureFileProcessorContainer,
                    DockerServices.TransactionProcessorAcl => this.ConfigureTransactionProcessorAclContainer,
                    DockerServices.ConfigurationHost => this.ConfigureMobileConfigHost,
                    DockerServices.ConfigurationService => this.ConfigureConfigurationServiceContainer,
                    DockerServices.EstateManagementUI => this.ConfigureEstateManagementUiContainer,
                    DockerServices.EstateReporting => this.ConfigureEstateReportingContainer,
                    DockerServices.SubscriptionService => this.ConfigureSubscriptionServiceContainer,
                    _ => throw new InvalidOperationException($"No startup plan exists for docker service [{service}]")
                };


            IReadOnlyList<IReadOnlyList<DockerServices>> startupGroups = this.GetStartupGroups();

            foreach (IReadOnlyList<DockerServices> startupGroup in startupGroups) {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.WhenAll(startupGroup
                                   .Where(service => (dockerServices & service) == service && !(this.UseSharedSql && service == DockerServices.SqlServer))
                                   .Select(service => StartWithTrace(ContainerSetupFunction(service), service, startupNetworks, cancellationToken)));
            }

            if ((dockerServices & DockerServices.KurrentDb) == DockerServices.KurrentDb) {
                KurrentDBProjectionManagementClient projectionClient = new(this.ConfigureKurrentDbSettings());
                this.ProjectionManager = new ProjectionManager(projectionClient);
                await this.LoadEventStoreProjections(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();

            String CatchupServiceBaseAddressResolver(String api) => $"https://127.0.0.1:{this.HostPorts[ContainerType.SubscriptionService]}";
            var httpClient = new HttpClient(new SocketsHttpHandler {
                                                                       SslOptions = new SslClientAuthenticationOptions {
                                                                                                                           RemoteCertificateValidationCallback = (sender,
                                                                                                                                                                  certificate,
                                                                                                                                                                  chain,
                                                                                                                                                                  errors) => true
                                                                                                                       }
                                                                   });
            this.SubscriptionServiceClient = new SubscriptionServiceClient(CatchupServiceBaseAddressResolver, httpClient);
            await this.CreateSubscriptions(cancellationToken);
        }
        catch (Exception startupException) {
            try {
                await this.StopContainersForScenarioRun(DockerServices.None).ConfigureAwait(false);
            }
            catch (Exception cleanupException) {
                throw new AggregateException("Scenario container startup failed and cleanup also failed.",
                    startupException,
                    cleanupException);
            }

            throw;
        }
    }
    
    protected async Task StartWithTrace(Func<ContainerBuilder> setupContainer, DockerServices service, List<INetwork> networks, CancellationToken cancellationToken) {
        DateTimeOffset startedAt = DateTimeOffset.UtcNow;
        this.Trace($"Starting container [{service}]");
        await StartContainer(setupContainer, networks, service, cancellationToken);
        if (service == DockerServices.ConfigurationService) {
            await this.SeedConfigurationService(cancellationToken).ConfigureAwait(false);
        }

        TimeSpan elapsed = DateTimeOffset.UtcNow - startedAt;
        this.Trace($"Container [{service}] started in {elapsed.TotalSeconds:N1}s");
    }

    public virtual ContainerBuilder ConfigureSqlContainer() {
        this.Trace("About to start SQL Server Container");
        (String imageName, Boolean useLatest) imageDetails = this.GetRequiredImageDetails(ContainerType.SqlServer);

        String containerName = this.ContainerNames[ContainerType.SqlServer];
        ContainerBuilder containerService = new ContainerBuilder(imageDetails.imageName)
                                            .WithName(containerName)  // similar to WithName()
                                            .WithEnvironment("ACCEPT_EULA", "Y")
                                            .WithEnvironment("SA_PASSWORD", this.SqlCredentials.password)
                                            .WithPortBinding(1433, true);

        return containerService;
    }

    public virtual ContainerBuilder ConfigureKurrentDbContainer() {
        this.Trace("About to Start Kurrent Db Container");

        Dictionary<String, String> environmentVariables = new(){
                                                                   {"EVENTSTORE_RUN_PROJECTIONS","all"},
                                                                   {"EVENTSTORE_START_STANDARD_PROJECTIONS","true"},
                                                                   {"EVENTSTORE_ENABLE_ATOM_PUB_OVER_HTTP","true"},
                                                                   {"EVENTSTORE_PROJECTION_EXECUTION_TIMEOUT","5000"}
                                                               };

        (String imageName, Boolean useLatest) imageDetails = this.GetRequiredImageDetails(ContainerType.KurrentDb);

        ContainerBuilder kurrentDbContainer = new(imageDetails.imageName);

        environmentVariables.Add("EVENTSTORE_INSECURE", "true");

        String logfilePath = "/var/log/kurrentdb";
        kurrentDbContainer = kurrentDbContainer.MountHostFolder(this.HostTraceFolder, logfilePath);


        this.Trace($"About to Start Kurrent Db Container using image [{imageDetails.imageName}]");
        String containerName = this.ContainerNames[ContainerType.KurrentDb];
        kurrentDbContainer = kurrentDbContainer.WithName(containerName)
                                               .WithEnvironment(environmentVariables)
                                               .WithPortBinding(DockerPorts.KurrentDbHttpPort, true);

        return kurrentDbContainer;
    }

    public virtual ContainerBuilder ConfigureMessagingServiceContainer() => this.SetupContainer("Messaging Service", ContainerType.MessagingService, DockerPorts.MessagingServicePort);

    public virtual ContainerBuilder ConfigureConfigurationServiceContainer() => this.SetupContainer("Configuration Service", ContainerType.ConfigurationService, DockerPorts.ConfigServicePort);

    public virtual ContainerBuilder ConfigureSubscriptionServiceContainer() => this.SetupContainer("Subscription Service", ContainerType.SubscriptionService, DockerPorts.SubscriptionServicePort);

    public virtual ContainerBuilder ConfigureSecurityServiceContainer() => this.SetupContainer("Security Service", ContainerType.SecurityService, DockerPorts.SecurityServicePort);

    public virtual ContainerBuilder ConfigureCallbackHandlerContainer() => this.SetupContainer("Callback Handler", ContainerType.CallbackHandler, DockerPorts.CallbackHandlerPort);

    public virtual ContainerBuilder ConfigureMobileConfigHost() => this.SetupContainer("Mobile Configuration Host", ContainerType.ConfigurationHost, DockerPorts.ConfigurationHostPort);

    public virtual ContainerBuilder ConfigureTestHostContainer() => this.SetupContainer("Test Host", ContainerType.TestHost, DockerPorts.TestHostPort);

    public virtual ContainerBuilder ConfigureTransactionProcessorContainer() => this.SetupContainer("Transaction Processor", ContainerType.TransactionProcessor, DockerPorts.TransactionProcessorPort);

    public virtual ContainerBuilder ConfigureTransactionProcessorAclContainer() => this.SetupContainer("Transaction Processor ACL", ContainerType.TransactionProcessorAcl, DockerPorts.TransactionProcessorAclPort);

    public virtual ContainerBuilder ConfigureFileProcessorContainer() => this.SetupContainer("File Processor", ContainerType.FileProcessor, DockerPorts.FileProcessorPort);

    public virtual ContainerBuilder ConfigureEstateReportingContainer() => this.SetupContainer("Estate Reporting", ContainerType.EstateReporting, DockerPorts.EstateReportingPort);

    public virtual ContainerBuilder ConfigureEstateManagementUiContainer() => this.SetupContainer("Estate Management UI", ContainerType.EstateManagementUI, DockerPorts.EstateManagementUiPort);

    protected ContainerBuilder SetupContainer(String containerDescription, ContainerType containerType, Int32 dockerPort ) {
        this.Trace($"About to Start {containerDescription} Container");

        Dictionary<String, String> environmentVariables = this.GetCommonEnvironmentVariables();

        if (containerType == ContainerType.EstateManagementUI) {
            environmentVariables.Remove("AppSettings:ClientId");
            environmentVariables.Remove("AppSettings:ClientSecret");
        }

        Dictionary<String, String> additionalEnvironmentVariables = this.GetAdditionalVariables(containerType);

        foreach (KeyValuePair<String, String> additionalEnvironmentVariable in additionalEnvironmentVariables) {
            environmentVariables.Add(additionalEnvironmentVariable.Key, additionalEnvironmentVariable.Value);
        }

        Dictionary<String, String> httpsVariables = this.ConfigureHttpsContainerVariables( dockerPort);
        foreach (KeyValuePair<String, String> httpsVariable in httpsVariables) {
            environmentVariables.Add(httpsVariable.Key, httpsVariable.Value);
        }

        (String imageName, Boolean useLatest) imageDetails = this.GetRequiredImageDetails(containerType);

        String containerName = this.ContainerNames[containerType];
        ContainerBuilder container = new ContainerBuilder(imageDetails.imageName).WithName(containerName)
                                                                                                 .WithEnvironment(environmentVariables)
                                                                                                 .MountHostFolder(this.HostTraceFolder);

        container = container.WithPortBinding(dockerPort, true);

        container = this.MountIntegrationTestCertificate(container);

        return container;
    }

    protected ContainerBuilder MountIntegrationTestCertificate(ContainerBuilder containerBuilder) {
        IntegrationTestCertificate certificate = this.IntegrationTestCertificate
                                                 ?? throw new InvalidOperationException("Integration test certificate was not initialised before container setup.");

        return containerBuilder.MountHostFolder(certificate.CertificateDirectory, certificate.ContainerCertificateDirectory);
    }

    protected Dictionary<String, String> ConfigureHttpsContainerVariables(Int32 dockerPort, String environmentName = "IntegrationTest") {
        IntegrationTestCertificate certificate = this.IntegrationTestCertificate
                                                 ?? throw new InvalidOperationException("Integration test certificate was not initialised before container setup.");

        Dictionary<String, String> environmentVariables = new Dictionary<String, String>();
        environmentVariables["ASPNETCORE_ENVIRONMENT"] = environmentName;
        environmentVariables["urls"] = $"https://*:{dockerPort}";
        environmentVariables["ServiceOptions:KestrelOptions:Path"] = certificate.GetContainerCertificatePath();
        environmentVariables["ServiceOptions:KestrelOptions:Password"] = certificate.Password;
        return environmentVariables;
    }


    public override async Task StopContainersForScenarioRun(DockerServices sharedDockerServices) {
        List<Exception> errors = [];
        foreach ((DockerServices service, IContainer container) in this.Containers.AsEnumerable().Reverse().ToList()) {
            if (service != DockerServices.None && (sharedDockerServices & service) == service)
                continue;
            try {
                if (!this.StoppedContainers.Contains(container)) {
                    await container.StopAsync(CancellationToken.None).ConfigureAwait(false);
                    this.StoppedContainers.Add(container);
                }
                await container.DisposeAsync().ConfigureAwait(false);
                this.StoppedContainers.Remove(container);
                this.Containers.RemoveAll(entry => ReferenceEquals(entry.Item2, container));
            }
            catch (Exception ex) {
                errors.Add(ex);
            }
        }

        // Retained containers may still depend on the network and certificate.
        if (this.Containers.Count == 0) {
            foreach (INetwork network in this.TestNetworks.AsEnumerable().Reverse().ToList()) {
                try {
                    if (!this.DeletedNetworks.Contains(network)) {
                        await network.DeleteAsync(CancellationToken.None).ConfigureAwait(false);
                        this.DeletedNetworks.Add(network);
                    }
                    await network.DisposeAsync().ConfigureAwait(false);
                    this.DeletedNetworks.Remove(network);
                    this.TestNetworks.RemoveAll(entry => ReferenceEquals(entry, network));
                }
                catch (Exception ex) {
                    errors.Add(ex);
                }
            }
        }

        if (this.Containers.Count == 0 && this.TestNetworks.Count == 0) {
            if (this.UseSharedSql && !this.ScenarioDatabases.IsEmpty) {
                try {
                    await this.DropScenarioDatabases().ConfigureAwait(false);
                }
                catch (Exception ex) {
                    errors.Add(ex);
                }
            }
            try {
                this.IntegrationTestCertificate?.Dispose();
                this.IntegrationTestCertificate = null;
                this.HostPorts.Clear();
            }
            catch (Exception ex) {
                errors.Add(ex);
            }
        }
        if (errors.Count > 0)
            throw new AggregateException("Scenario resource cleanup failed.", errors);
    }

    private async Task DropScenarioDatabases() {
        SqlServerTestRunFixture sharedSql = this.SharedSql!;
        SqlConnectionStringBuilder connectionString = new() {
            DataSource = $"127.0.0.1,{sharedSql.MappedPort}",
            InitialCatalog = "master",
            UserID = sharedSql.UserName,
            Password = sharedSql.Password,
            Encrypt = false,
            Pooling = false,
            ConnectTimeout = 10
        };
        await using SqlConnection connection = new(connectionString.ConnectionString);
        await connection.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        List<Exception> errors = [];
        foreach (String databaseName in this.ScenarioDatabases.Keys) {
            try {
                await using SqlCommand command = new(@"
IF DB_ID(@name) IS NOT NULL
BEGIN
    DECLARE @sql nvarchar(max) = N'ALTER DATABASE ' + QUOTENAME(@name) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@name);
    EXEC sys.sp_executesql @sql;
END", connection);
                command.CommandTimeout = 120;
                command.Parameters.AddWithValue("@name", databaseName);
                await command.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
                this.ScenarioDatabases.TryRemove(databaseName, out _);
            }
            catch (Exception ex) {
                errors.Add(ex);
            }
        }
        if (errors.Count > 0)
            throw new AggregateException("Failed to drop scenario databases.", errors);
    }

    protected virtual List<String> GetRequiredProjections() {
        List<String> requiredProjections = [
                                               "MerchantAggregator.js",
                                               "MerchantBalanceCalculator.js",
                                               "MerchantBalanceProjection.js"
                                           ];

        return requiredProjections;
    }

    protected virtual async Task LoadEventStoreProjections(CancellationToken cancellationToken) {
        //Start our Continuous Projections - we might decide to do this at a different stage, but now lets try here
        String projectionsFolder = "projections/continuous";

        if (!String.IsNullOrWhiteSpace(projectionsFolder)) {
            DirectoryInfo di = new(projectionsFolder);

            if (di.Exists) {
                IReadOnlyList<FileInfo> files = this.ProjectionManager.GetProjectionFiles();
                List<String> requiredProjections = this.GetRequiredProjections();
                List<String> projectionNames = new();

                foreach (FileInfo file in files) {
                    if (!requiredProjections.Contains(file.Name))
                        continue;

                    String projection = await RemoveProjectionTestSetup(file);
                    String projectionName = file.Name.Replace(".js", String.Empty);

                    this.Trace($"Creating projection [{projectionName}] from file [{file.FullName}]");
                    await this.ProjectionManager.CreateContinuousProjection(projectionName, projection, cancellationToken)
                        .ConfigureAwait(false);

                    projectionNames.Add(projectionName);
                    this.Trace($"Projection [{projectionName}] created");
                }

                // Now check the create status of each
                foreach (String projectionName in projectionNames) {
                    await Retry.For(async cancellationToken => {
                        cancellationToken.ThrowIfCancellationRequested();
                        ProjectionDetails projectionDetails = await this.ProjectionManager.GetProjectionStatus(projectionName, cancellationToken)
                                                                        .ConfigureAwait(false);

                        if (IsTerminalProjectionStatus(projectionDetails.Status)) {
                            throw new TerminalProjectionException(
                                $"Projection [{projectionName}] entered terminal state [{projectionDetails.Status}]");
                        }

                        projectionDetails.Status.ShouldBe("Running", $"Projection [{projectionName}] is {projectionDetails.Status}");
                        this.Trace($"Projection [{projectionName}] running");
                    },
                    cancellationToken,
                    exception => exception is not TerminalProjectionException,
                    TimeSpan.FromMinutes(3),
                    TimeSpan.FromSeconds(5));
                }
            }
        }

        this.Trace("Loaded projections");
    }

    private static async Task<String> RemoveProjectionTestSetup(FileInfo file) {
        // Read the file
        String[] projectionLines = await File.ReadAllLinesAsync(file.FullName);

        // Find the end of the test setup code
        Int32 index = Array.IndexOf(projectionLines, "//endtestsetup");
        List<String> projectionLinesList = projectionLines.ToList();

        // Remove the test setup code
        projectionLinesList.RemoveRange(0, index + 1);
        // Rebuild the string from the lines
        String projection = String.Join(Environment.NewLine, projectionLinesList);

        return projection;
    }

    protected virtual void SetHostTraceFolder(String scenarioName, DateTimeOffset? runStartedAt = null) {
        String ciEnvVar = Environment.GetEnvironmentVariable("CI");

        Boolean isCI = (!String.IsNullOrEmpty(ciEnvVar) && String.Compare(ciEnvVar, Boolean.TrueString, StringComparison.InvariantCultureIgnoreCase) == 0);
        Boolean isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        this.HostTraceFolder = BuildHostTraceFolderPath(scenarioName, runStartedAt, isCI, isWindows);

        if (Directory.Exists(this.HostTraceFolder) == false) {
            this.Trace($"[{this.HostTraceFolder}] does not exist");
            Directory.CreateDirectory(this.HostTraceFolder);
            this.Trace($"[{this.HostTraceFolder}] created");
        }
        else {
            this.Trace($"[{this.HostTraceFolder}] already exists");
        }

        this.Trace($"HostTraceFolder is [{this.HostTraceFolder}]");
    }

    protected static String BuildHostTraceFolderPath(String scenarioName,
                                                     DateTimeOffset? runStartedAt,
                                                     Boolean isCI,
                                                     Boolean isWindows) {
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
}

public class ProjectionManager {
    private readonly KurrentDBProjectionManagementClient ProjectionClient;

    public ProjectionManager(KurrentDBProjectionManagementClient projectionClient) {
        this.ProjectionClient = projectionClient;
    }

    public virtual IReadOnlyList<FileInfo> GetProjectionFiles(String path = "projections/continuous") {
        return new DirectoryInfo(path).GetFiles();
    }

    public virtual Task CreateContinuousProjection(String projectionName,
                                                   String projection,
                                                   CancellationToken cancellationToken) {
        return this.ProjectionClient.CreateContinuousAsync(projectionName, projection, trackEmittedStreams: true, cancellationToken: cancellationToken);
    }

    public virtual Task<ProjectionDetails> GetProjectionStatus(String projectionName,
                                                               CancellationToken cancellationToken) {
        return this.ProjectionClient.GetStatusAsync(projectionName, cancellationToken: cancellationToken);
    }

    public static Boolean IsTerminalProjectionStatus(String status) {
        return String.Equals(status, "Faulted", StringComparison.OrdinalIgnoreCase)
               || String.Equals(status, "Stopped", StringComparison.OrdinalIgnoreCase)
               || String.Equals(status, "Completed", StringComparison.OrdinalIgnoreCase)
               || String.Equals(status, "Aborted", StringComparison.OrdinalIgnoreCase);
    }

    public sealed class TerminalProjectionException : InvalidOperationException {
        public TerminalProjectionException(String message)
            : base(message) {
        }
    }
}
