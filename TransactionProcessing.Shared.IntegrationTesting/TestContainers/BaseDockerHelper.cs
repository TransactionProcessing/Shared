/*using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using TransactionProcessing.UnionResults;
using System.Net.Http.Headers;
using TransactionProcessing.Shared.Serialisation;

namespace TransactionProcessing.Shared.IntegrationTesting.TestContainers;

using HealthChecks;
using KurrentDB.Client;
using Logger;
using Microsoft.Data.SqlClient;
using Shouldly;
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

public abstract class BaseDockerHelper{
    private const String UnsupportedContainerTypeMessage = "Unsupported container type.";

    public Boolean SkipHealthChecks;

    public Dictionary<ContainerType, Dictionary<String,String>> AdditionalVariables = new();

    public (String URL, String UserName, String Password)? DockerCredentials;

    public ILogger Logger;

    public (String usename, String password) SqlCredentials = ("sa", "thisisalongpassword123!");
    
    public String SqlServerContainerName;

    public Guid TestId;
    
    public String ScenarioName;

    protected String CallbackHandlerContainerName;
    protected String EstateReportingContainerName;

    protected String SubscriptionServiceContainerName;

    protected Int32 CallbackHandlerPort;
    protected Int32 EstateReportingPort;

    protected Int32 SubscriptionServicePort;

    protected (String clientId, String clientSecret) ClientDetails;

    protected List<(DockerServices, IContainer)> Containers;

    protected readonly Object ContainerStateLock = new();

    protected String KurrentDbContainerName;

    public String ConfigHostContainerName;
    public Int32 ConfigHostPort;
    protected String ConfigServiceContainerName;
    public Int32 ConfigServicePort { get; private set; }
    protected Int32 KurrentDbHttpPort;
    protected Int32 KurrentDbSecureHttpPort;

    protected String FileProcessorContainerName;

    protected Int32 FileProcessorPort;

    protected readonly IHealthCheckClient HealthCheckClient;

    protected static readonly HttpClient KurrentDbHealthCheckClient = CreateKurrentDbHealthCheckClient();

    protected Dictionary<ContainerType, Int32> HostPorts = new();

    protected String HostTraceFolder;

    protected Dictionary<ContainerType, (String imageName, Boolean useLatest)> ImageDetails = new();

    protected String MessagingServiceContainerName;

    protected Int32 MessagingServicePort;

    protected (Int32 pollingInterval, Int32 cacheDuration) PersistentSubscriptionSettings = (10, 0);

    public DockerServices RequiredDockerServices;

    protected String SecurityServiceContainerName;

    protected Int32 SecurityServicePort;

    protected String TestHostContainerName;

    protected Int32 TestHostServicePort;

    protected List<INetwork> TestNetworks;

    private readonly HashSet<IContainer> borrowedContainers = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<INetwork> borrowedNetworks = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<IContainer> stoppedContainers = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<INetwork> deletedNetworks = new(ReferenceEqualityComparer.Instance);

    /// <summary>Registers a container as soon as it is built, before starting it.</summary>
    protected void RegisterContainer(DockerServices service, IContainer container, DockerResourceOwnership ownership)
    {
        if (!Enum.IsDefined(ownership))
            throw new ArgumentOutOfRangeException(nameof(ownership));
        lock (this.ContainerStateLock)
        {
            this.Containers.Add((service, container));
            if (ownership == DockerResourceOwnership.Borrowed)
                this.borrowedContainers.Add(container);
        }
    }

    /// <summary>Registers a scenario network. Borrowed networks are never deleted by the helper.</summary>
    protected void RegisterNetwork(INetwork network, DockerResourceOwnership ownership)
    {
        if (!Enum.IsDefined(ownership))
            throw new ArgumentOutOfRangeException(nameof(ownership));
        lock (this.ContainerStateLock)
        {
            this.TestNetworks.Add(network);
            if (ownership == DockerResourceOwnership.Borrowed)
                this.borrowedNetworks.Add(network);
        }
    }

    protected Boolean IsBorrowed(IContainer container)
    {
        lock (this.ContainerStateLock)
            return this.borrowedContainers.Contains(container);
    }

    protected Boolean IsBorrowed(INetwork network)
    {
        lock (this.ContainerStateLock)
            return this.borrowedNetworks.Contains(network);
    }

    // A failed start may leave a partially created container. Dispose handles its removal.
    protected void MarkContainerForDisposal(IContainer container)
    {
        lock (this.ContainerStateLock)
            this.stoppedContainers.Add(container);
    }

    protected async Task CleanUpContainer(IContainer container)
    {
        Boolean stopped;
        lock (this.ContainerStateLock)
            stopped = this.stoppedContainers.Contains(container);

        if (!stopped)
        {
            await container.StopAsync(CancellationToken.None).ConfigureAwait(false);
            lock (this.ContainerStateLock)
                this.stoppedContainers.Add(container);
        }

        await container.DisposeAsync().ConfigureAwait(false);
        lock (this.ContainerStateLock)
            this.stoppedContainers.Remove(container);
    }

    protected async Task CleanUpNetwork(INetwork network)
    {
        Boolean deleted;
        lock (this.ContainerStateLock)
            deleted = this.deletedNetworks.Contains(network);

        if (!deleted)
        {
            await network.DeleteAsync(CancellationToken.None).ConfigureAwait(false);
            lock (this.ContainerStateLock)
                this.deletedNetworks.Add(network);
        }

        await network.DisposeAsync().ConfigureAwait(false);
        lock (this.ContainerStateLock)
            this.deletedNetworks.Remove(network);
    }

    /// <summary>Releases the helper's reference after the external owner has finished with the resource.</summary>
    protected void ReleaseBorrowedContainer(IContainer container)
    {
        lock (this.ContainerStateLock)
        {
            if (this.borrowedContainers.Remove(container))
                this.Containers.RemoveAll(entry => ReferenceEquals(entry.Item2, container));
        }
    }

    protected void ReleaseBorrowedNetwork(INetwork network)
    {
        lock (this.ContainerStateLock)
        {
            if (this.borrowedNetworks.Remove(network))
                this.TestNetworks.RemoveAll(entry => ReferenceEquals(entry, network));
        }
    }

    protected String TransactionProcessorAclContainerName;
    
    protected Int32 TransactionProcessorAclPort;

    protected String TransactionProcessorContainerName;

    protected Int32 TransactionProcessorPort;

    protected Boolean UseSecureSqlServerDatabase;

    protected SqlServerTestRunFixture SharedSqlServerFixture;

    
    protected BaseDockerHelper(Boolean skipHealthChecks=false) {
        this.SkipHealthChecks = skipHealthChecks;
        this.Containers = new ();
        this.TestNetworks = new List<INetwork>();
        this.HealthCheckClient = new HealthCheckClient(
            new HttpClient(new SocketsHttpHandler{
                SslOptions = new SslClientAuthenticationOptions{
                    RemoteCertificateValidationCallback = (sender,
                        certificate,
                        chain,
                        errors) => true
                }
            }),
            message => this.Trace(message));
        
        foreach (DockerServiceMetadata service in DockerServiceCatalog.Services)
        {
            this.ImageDetails.Add(service.ContainerType, (service.Image, true));
        }

        this.HostPorts = new Dictionary<ContainerType, Int32>();
    }

    public Boolean IsSecureKurrentDb { get; protected set; }

    // Later layers replace earlier values. Return a new dictionary so overrides never mutate their inputs.
    protected static Dictionary<String, String> MergeEnvironmentVariables(
        params IEnumerable<KeyValuePair<String, String>>?[] layers)
    {
        Dictionary<String, String> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (IEnumerable<KeyValuePair<String, String>>? layer in layers)
        {
            if (layer is null) continue;
            foreach (KeyValuePair<String, String> item in layer)
                result[item.Key] = item.Value;
        }
        return result;
    }

    public virtual Dictionary<String,String> GetAdditionalVariables(ContainerType containerType){
        Dictionary<String, String> defaults = new()
        {
            ["Logging:LogLevel:Microsoft"] = "Information",
            ["Logging:LogLevel:Default"] = "Information",
            ["Logging:EventLog:LogLevel"] = "Default=None"
        };

        if (DockerServiceCatalog.TryGet(containerType, out DockerServiceMetadata? service) &&
            service?.HealthServiceId is not null && service.HealthServiceName is not null)
        {
            defaults["HealthMonitoring:Service:ServiceId"] = service.HealthServiceId;
            defaults["HealthMonitoring:Service:Name"] = service.HealthServiceName;
        }

        this.AdditionalVariables.TryGetValue(containerType, out Dictionary<String, String>? scenario);
        return MergeEnvironmentVariables(defaults, scenario);
    }

    protected Dictionary<String, String> BuildEnvironmentVariables(
        ContainerType containerType,
        Dictionary<String, String> serviceDefaults,
        Boolean includeCommon = true)
    {
        Dictionary<String, String>? common = includeCommon ? this.GetCommonEnvironmentVariables() : null;
        Dictionary<String, String> derived = this.GetAdditionalVariables(containerType);
        this.AdditionalVariables.TryGetValue(containerType, out Dictionary<String, String>? scenario);
        return MergeEnvironmentVariables(common, serviceDefaults, derived, scenario);
    }

    public virtual Dictionary<String, String> GetCommonEnvironmentVariables(){
        Int32 securityServicePort = this.GetSecurityServicePort();

        return new Dictionary<String, String>() {
            {"EventStoreSettings:ConnectionString", this.GenerateKurrentDbConnectionString()},
            {"AppSettings:PersistentSubscriptionPollingInSeconds", this.PersistentSubscriptionSettings.pollingInterval.ToString()},
            {"AppSettings:InternalSubscriptionServiceCacheDuration", this.PersistentSubscriptionSettings.cacheDuration.ToString()},
            {"AppSettings:SubscriptionConfiguration:PersistentSubscriptionPollingInSeconds", this.PersistentSubscriptionSettings.pollingInterval.ToString()},
            {"AppSettings:SubscriptionConfiguration:InternalSubscriptionServiceCacheDuration", this.PersistentSubscriptionSettings.cacheDuration.ToString()},
            {"AppSettings:SecurityService", $"https://{this.SecurityServiceContainerName}:{securityServicePort}"},
            {"SecurityConfiguration:Authority", $"https://{this.SecurityServiceContainerName}:{securityServicePort}"},
            {"AppSettings:ClientId", this.ClientDetails.clientId},
            {"AppSettings:ClientSecret", this.ClientDetails.clientSecret},
            //{"AppSettings:HttpClientIgnoreCertificateErrors", "true"},
            {"AppSettings:MessagingServiceApi", $"https://{this.MessagingServiceContainerName}:{DockerPorts.MessagingServicePort}"},
            {"AppSettings:TransactionProcessorApi", $"https://{this.TransactionProcessorContainerName}:{DockerPorts.TransactionProcessorPort}"},
            {"AppSettings:FileProcessorApi", $"https://{this.FileProcessorContainerName}:{DockerPorts.FileProcessorPort}"},
            {"ConnectionStrings:HealthCheck", this.SetConnectionString("master", this.UseSecureSqlServerDatabase)},
            {"EventStoreSettings:Insecure", this.IsSecureKurrentDb.ToString()}
            
        };
    }

    protected void ConfigureHttpsContainer(
        Dictionary<String, String> environmentVariables,
        Int32 dockerPort,
        String environmentName = "IntegrationTest")
    {
        IntegrationTestCertificate certificate = this.IntegrationTestCertificate
            ?? throw new InvalidOperationException("Integration test certificate was not initialised before container setup.");

        environmentVariables["ASPNETCORE_ENVIRONMENT"] = environmentName;
        environmentVariables["urls"] = $"https://*:{dockerPort}";
        environmentVariables["ServiceOptions:KestrelOptions:Path"] = certificate.GetContainerCertificatePath();
        environmentVariables["ServiceOptions:KestrelOptions:Password"] = certificate.Password;
    }

    protected ContainerBuilder MountIntegrationTestCertificate(ContainerBuilder containerBuilder)
    {
        IntegrationTestCertificate certificate = this.IntegrationTestCertificate
            ?? throw new InvalidOperationException("Integration test certificate was not initialised before container setup.");

        return containerBuilder.MountHostFolder(
            certificate.CertificateDirectory,
            certificate.ContainerCertificateDirectory);
    }

    protected virtual IReadOnlyList<IReadOnlyList<DockerServices>> GetStartupGroups()
    {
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

    public Int32? GetHostPort(ContainerType key) =>
        key switch {
            ContainerType.CallbackHandler => this.CallbackHandlerPort,            
            ContainerType.ConfigurationHost => this.ConfigHostPort,
            ContainerType.ConfigurationService => this.ConfigServicePort,
            ContainerType.FileProcessor => this.FileProcessorPort,
            ContainerType.MessagingService => this.MessagingServicePort,
            ContainerType.SecurityService => this.SecurityServicePort,
            ContainerType.TestHost => this.TestHostServicePort,
            ContainerType.TransactionProcessor => this.TransactionProcessorPort,
            ContainerType.TransactionProcessorAcl => this.TransactionProcessorAclPort,
            ContainerType.SqlServer => this.SqlServerPort,
            ContainerType.EstateManagementUI => this.EstateManagementUiPort,
            ContainerType.EstateReporting => this.EstateReportingPort,
            ContainerType.SubscriptionService => this.SubscriptionServicePort,
            _ when key == ContainerType.KurrentDb && this.IsSecureKurrentDb => this.KurrentDbSecureHttpPort,
            _ when key == ContainerType.KurrentDb && this.IsSecureKurrentDb == false => this.KurrentDbHttpPort,
            _ => null
    };

    public Result<(String imageName, Boolean useLatest)> GetImageDetails(ContainerType key){
        KeyValuePair<ContainerType, (String imageName, Boolean useLatest)> details = this.ImageDetails.SingleOrDefault(c => c.Key == key);
        if (details.Equals(default(KeyValuePair<ContainerType, (String, Boolean)>))){
            return new Error(ErrorType.Failure, $"No image details found for Container Type [{key}]");
        }

        return Results.Ok(details.Value);
    }

    private (String imageName, Boolean useLatest) GetRequiredImageDetails(ContainerType key)
    {
        var result = this.GetImageDetails(key);
        if (result.Value is Success<(String imageName, Boolean useLatest)> success)
            return success.Value;

        throw new InvalidOperationException(result.GetErrors().FirstOrDefault()?.Message ?? "An uninitialized result has no outcome.");
    }

    public void SetHostPort(ContainerType key, Int32 hostPort)
    {
        if (!DockerServiceCatalog.TryGet(key, out _))
            throw new ArgumentOutOfRangeException(nameof(key), key, UnsupportedContainerTypeMessage);
        if (hostPort is < 0 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(hostPort), hostPort, "Port must be between 0 and 65535.");

        if (hostPort == 0)
            this.HostPorts.Remove(key);
        else
            this.HostPorts[key] = hostPort;
    }

    public void SetImageDetails(ContainerType key, (String imageName, Boolean useLatest) newDetails)
    {
        if (!DockerServiceCatalog.TryGet(key, out _))
            throw new ArgumentOutOfRangeException(nameof(key), key, UnsupportedContainerTypeMessage);
        if (String.IsNullOrWhiteSpace(newDetails.imageName) || newDetails.imageName.Any(Char.IsWhiteSpace))
            throw new ArgumentException("Image name must be nonempty and contain no whitespace.", nameof(newDetails));

        this.ImageDetails[key] = newDetails;
    }

    protected ContainerBuilder BindHostPort(ContainerBuilder builder, ContainerType type, Int32 containerPort) =>
        this.HostPorts.TryGetValue(type, out Int32 hostPort)
            ? builder.WithPortBinding(hostPort, containerPort)
            : builder.WithPortBinding(containerPort, true);

    protected ContainerBuilder CreateContainerBuilder(
        ContainerType type,
        String containerName,
        Dictionary<String, String> environmentVariables)
    {
        if (!DockerServiceCatalog.TryGet(type, out DockerServiceMetadata? service) || service is null)
            throw new ArgumentOutOfRangeException(nameof(type), type, UnsupportedContainerTypeMessage);

        String imageName = this.GetRequiredImageDetails(type).imageName;
        ContainerBuilder builder = new ContainerBuilder(imageName)
            .WithName(containerName)
            .WithEnvironment(environmentVariables);

        return this.BindHostPort(builder, type, service.ContainerPort);
    }

        this.ConfigureHttpsContainer(environmentVariables, DockerPorts.CallbackHandlerPort);

        this.ConfigureHttpsContainer(environmentVariables, service.ContainerPort);
        ContainerBuilder builder = this.CreateContainerBuilder(type, containerName, environmentVariables)
            .MountHostFolder(this.HostTraceFolder);
        return this.MountIntegrationTestCertificate(builder);
    }

        ContainerBuilder callbackHandlerContainer = new ContainerBuilder(imageDetails.imageName)
            .WithName(this.CallbackHandlerContainerName)  // similar to WithName()
            .WithEnvironment(environmentVariables)
            .MountHostFolder(this.HostTraceFolder)
            .WithPortBinding(DockerPorts.CallbackHandlerPort, true);

        callbackHandlerContainer = this.MountIntegrationTestCertificate(callbackHandlerContainer);

        environmentVariables = this.BuildEnvironmentVariables(ContainerType.CallbackHandler, environmentVariables);
        return this.CreateApplicationContainerBuilder(
            ContainerType.CallbackHandler, this.CallbackHandlerContainerName, environmentVariables);
    }

    public virtual void SetupContainerNames(){
        // Setup the container names
        String Name(DockerServices service) => $"{DockerServiceCatalog.Get(service).NamePrefix}{this.TestId:N}";
        this.SqlServerContainerName = Name(DockerServices.SqlServer);
        this.KurrentDbContainerName = Name(DockerServices.KurrentDb);
        this.SecurityServiceContainerName = Name(DockerServices.SecurityService);
        this.TestHostContainerName = Name(DockerServices.TestHost);
        this.CallbackHandlerContainerName = Name(DockerServices.CallbackHandler);
        this.FileProcessorContainerName = Name(DockerServices.FileProcessor);
        this.MessagingServiceContainerName = Name(DockerServices.MessagingService);
        this.TransactionProcessorContainerName = Name(DockerServices.TransactionProcessor);
        this.TransactionProcessorAclContainerName = Name(DockerServices.TransactionProcessorAcl);
        this.ConfigHostContainerName = Name(DockerServices.ConfigurationHost);
        this.ConfigServiceContainerName = Name(DockerServices.ConfigurationService);
        this.EstateManagementUiContainerName = Name(DockerServices.EstateManagementUI);
        this.EstateReportingContainerName = Name(DockerServices.EstateReporting);
        this.SubscriptionServiceContainerName = Name(DockerServices.SubscriptionService);
    }

    protected Int32 EstateManagementUiPort;
    protected Int32 SqlServerPort;

    public void UseSharedSqlServer(SqlServerTestRunFixture fixture)
    {
        this.SharedSqlServerFixture = fixture ?? throw new ArgumentNullException(nameof(fixture));
        this.SqlServerContainerName = fixture.ContainerName;
        this.SqlServerPort = fixture.MappedPort;
        this.SqlCredentials = (fixture.UserName, fixture.Password);
    }

    protected String EstateManagementUiContainerName;

    public virtual ContainerBuilder SetupKurrentDbContainer(){
        this.Trace("About to Start Kurrent Db Container");

        Dictionary<String, String> environmentVariables = new(){
            {"EVENTSTORE_RUN_PROJECTIONS","all"},
            {"EVENTSTORE_START_STANDARD_PROJECTIONS","true"},
            {"EVENTSTORE_ENABLE_ATOM_PUB_OVER_HTTP","true"},
            {"EVENTSTORE_PROJECTION_EXECUTION_TIMEOUT","5000"}
        };

        if (!this.IsSecureKurrentDb){
            environmentVariables.Add("EVENTSTORE_INSECURE","true");
        }
        else{
            String certsPath = "/etc/kurrentdb/certs";

            // Certificates configuration
            environmentVariables.Add("EVENTSTORE_CertificateFile",$"{certsPath}/node1/node.crt");
            environmentVariables.Add("EVENTSTORE_CertificatePrivateKeyFile",$"{certsPath}/node1/node.key");
            environmentVariables.Add("EVENTSTORE_TrustedRootCertificatesPath", $"{certsPath}/ca");
            environmentVariables.Add("EVENTSTORE_INSECURE","false");
        }

        String logfilePath = "/var/log/kurrentdb";
        kurrentDbContainer = kurrentDbContainer.MountHostFolder(this.HostTraceFolder, logfilePath);

        
        this.Trace($"About to Start Kurrent Db Container using image [{imageDetails.imageName}]");

        kurrentDbContainer = kurrentDbContainer.WithName(this.KurrentDbContainerName)  // similar to WithName()
            .WithEnvironment(environmentVariables)
            .WithPortBinding(DockerPorts.KurrentDbHttpPort, true);
        
        return kurrentDbContainer;
    }
    
    public virtual ContainerBuilder SetupFileProcessorContainer(){
        this.Trace("About to Start File Processor Container");

        String ciEnvVar = Environment.GetEnvironmentVariable("CI");
        Boolean isCi = !String.IsNullOrEmpty(ciEnvVar) && String.Compare(ciEnvVar, Boolean.TrueString, StringComparison.InvariantCultureIgnoreCase) == 0;

        Dictionary<String, String> environmentVariables = new();
        environmentVariables.Add("ConnectionStrings:TransactionProcessorReadModel", this.SetConnectionString("TransactionProcessorReadModel", this.UseSecureSqlServerDatabase));

        String bulkFilesRoot = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? (isCi ? @"C:\Users\runneradmin\txnproc\bulkfiles" : @"C:\home\txnproc\bulkfiles")
            : (isCi ? "/home/runner/bulkfiles" : "/home/txnproc/bulkfiles");

        environmentVariables.Add("AppSettings:TemporaryFileLocation",Path.Combine(bulkFilesRoot, "temporary"));
        environmentVariables.Add("AppSettings:FileProfiles:0:ListeningDirectory",Path.Combine(bulkFilesRoot, "safaricom"));
        environmentVariables.Add("AppSettings:FileProfiles:1:ListeningDirectory",Path.Combine(bulkFilesRoot, "voucher"));

        Dictionary<String, String> additionalEnvironmentVariables = this.GetAdditionalVariables(ContainerType.FileProcessor);

        foreach (KeyValuePair<String, String> additionalEnvironmentVariable in additionalEnvironmentVariables)
        {
            environmentVariables.Add(additionalEnvironmentVariable.Key, additionalEnvironmentVariable.Value);
        }

        this.ConfigureHttpsContainer(environmentVariables, DockerPorts.FileProcessorPort);

        (String imageName, Boolean useLatest) imageDetails = this.GetRequiredImageDetails(ContainerType.FileProcessor);

        ContainerBuilder fileProcessorContainer = new ContainerBuilder(imageDetails.imageName)
            .WithName(this.FileProcessorContainerName)  // similar to WithName()
            .WithEnvironment(environmentVariables)
            .MountHostFolder(this.HostTraceFolder)
            .WithPortBinding(DockerPorts.FileProcessorPort, true);

        fileProcessorContainer = this.MountIntegrationTestCertificate(fileProcessorContainer);
        
        // Mount the folder to upload files
        String uploadFolder = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? (isCi ? @"C:\Users\runneradmin\txnproc\reqnroll" : @"C:\home\txnproc\reqnroll")
            : (isCi ? "/home/runner/reqnroll" : "/home/txnproc/reqnroll");

        String containerFolder = "/home/txnproc/bulkfiles";
        Directory.CreateDirectory(uploadFolder);
        fileProcessorContainer = fileProcessorContainer.MountHostFolder(uploadFolder, containerFolder);
        return fileProcessorContainer;
    }

    protected virtual ContainerBuilder SetupEstateManagementUiContainer()
    {
        Trace("About to Start Estate Management UI Container");

        Dictionary<String, String> environmentVariables = new();


        environmentVariables.Add("AppSettings:Authority", $"https://{this.SecurityServiceContainerName}:0");  // The port is set to 0 to stop defaulting to 443
        environmentVariables.Add("AppSettings:SecurityServiceLocalPort", $"{DockerPorts.SecurityServicePort}");
        environmentVariables.Add("AppSettings:SecurityServicePort", $"{this.SecurityServicePort}");
        environmentVariables.Add("AppSettings:IsIntegrationTest", "true");
        environmentVariables.Add("EstateManagementScope", "estateManagement");
        environmentVariables.Add("urls", "https://*:5004");
        environmentVariables.Add($"AppSettings:ClientId", "estateUIClient");
        environmentVariables.Add($"AppSettings:ClientSecret", "Secret1");
        environmentVariables.Add($"AppSettings:BackEndClientId", "serviceClient");
        environmentVariables.Add($"AppSettings:BackEndClientSecret", "Secret1");
        environmentVariables.Add($"DataReloadConfig:DefaultInSeconds", "1");
        environmentVariables.Add(
            "AppSettings:EstateReportingApi",
            $"https://{this.EstateReportingContainerName}:{DockerPorts.EstateReportingPort}");
        environmentVariables.Add("ConnectionStrings:TransactionProcessorReadModel", this.SetConnectionString("TransactionProcessorReadModel", this.UseSecureSqlServerDatabase));

        this.ConfigureHttpsContainer(environmentVariables, DockerPorts.EstateManagementUiPort);

        (String imageName, Boolean useLatest) imageDetails = this.GetRequiredImageDetails(ContainerType.EstateManagementUI);

        ContainerBuilder containerBuilder = new ContainerBuilder(imageDetails.imageName)
            .WithName(this.EstateManagementUiContainerName)
            .WithEnvironment(environmentVariables)
            .MountHostFolder(this.HostTraceFolder)
            .WithPortBinding(DockerPorts.EstateManagementUiPort,true);

        containerBuilder = this.MountIntegrationTestCertificate(containerBuilder);

        return containerBuilder;
    }

    public virtual ContainerBuilder SetupSubscriptionServiceContainer() {
        this.Trace("About to Start Subscription Service Container");

        Dictionary<String, String> environmentVariables = new();
        environmentVariables.Add("ConnectionStrings:KurrentDb", this.GenerateKurrentDbConnectionString());
        environmentVariables.Add("ConnectionStrings:SubscriptionServiceDb", this.SetConnectionString("SubscriptionService", this.UseSecureSqlServerDatabase));
        this.ConfigureHttpsContainer(environmentVariables, DockerPorts.SubscriptionServicePort);
        
        (String imageName, Boolean useLatest) imageDetails = this.GetRequiredImageDetails(ContainerType.SubscriptionService);

        ContainerBuilder subscriptionServiceContainer = new ContainerBuilder(imageDetails.imageName).WithName(this.SubscriptionServiceContainerName)
                                                                                                    .WithEnvironment(environmentVariables)
                                                                                                    .MountHostFolder(this.HostTraceFolder)
                                                                                                    .WithPortBinding(DockerPorts.SubscriptionServicePort, true);

        subscriptionServiceContainer = this.MountIntegrationTestCertificate(subscriptionServiceContainer);

        return subscriptionServiceContainer;
    }

    public virtual ContainerBuilder SetupConfigHostContainer()
    {
        this.Trace("About to Start Config Host Container");
        Dictionary<String, String> environmentVariables = new();
        environmentVariables.Add("AppSettings:InMemoryDatabase", "true");
        environmentVariables.Add(
            "ConnectionStrings:ConfigurationDatabase",
            this.SetConnectionString("master", this.UseSecureSqlServerDatabase));
        this.ConfigureHttpsContainer(environmentVariables, DockerPorts.ConfigurationHostPort);

        (String imageName, Boolean useLatest) imageDetails = this.GetRequiredImageDetails(ContainerType.ConfigurationHost);

        ContainerBuilder configHostContainer = new ContainerBuilder(imageDetails.imageName).WithName(this.ConfigHostContainerName)
                                                                                           .WithEnvironment(environmentVariables)
                                                                                           .MountHostFolder(this.HostTraceFolder)
                                                                                           .WithPortBinding(DockerPorts.ConfigurationHostPort, true);

        configHostContainer = this.MountIntegrationTestCertificate(configHostContainer);

        return configHostContainer;
    }

    public virtual ContainerBuilder SetupConfigurationServiceContainer()
    {
        this.Trace("About to Start Configuration Service Container");
        Dictionary<String, String> environmentVariables = new()
        {
            ["ConnectionStrings:ConfigurationService"] = this.SetConnectionString($"ConfigurationService-{this.TestId}", this.UseSecureSqlServerDatabase),
            ["Bootstrap:AdminUsername"] = Environment.GetEnvironmentVariable("CONFIG_ADMIN_USERNAME") ?? "integration-admin",
            ["Bootstrap:AdminPassword"] = Environment.GetEnvironmentVariable("CONFIG_ADMIN_PASSWORD") ?? "integration-test-password",
            ["ConfigurationTransform:FileProcessorContainerName"] = this.FileProcessorContainerName,
            ["ConfigurationTransform:SecurityServiceContainerName"] = this.SecurityServiceContainerName,
            ["ConfigurationTransform:MessagingServiceContainerName"] = this.MessagingServiceContainerName,
            ["ConfigurationTransform:TransactionProcessorContainerName"] = this.TransactionProcessorContainerName,
            ["ConfigurationTransform:EstateReportingContainerName"] = this.EstateReportingContainerName,
            ["ConfigurationTransform:SqlServerContainerName"] = this.SqlServerContainerName,
            ["ConfigurationTransform:KurrentDbContainerName"] = this.KurrentDbContainerName,
            ["ConfigurationTransform:TestHostContainerName"] = this.TestHostContainerName,
            ["ConfigurationTransform:SqlUsername"] = this.SqlCredentials.usename,
            ["ConfigurationTransform:SqlPassword"] = this.SqlCredentials.password
        };

        foreach (KeyValuePair<String, String> item in this.GetAdditionalVariables(ContainerType.ConfigurationService))
        {
            environmentVariables[item.Key] = item.Value;
        }

        this.ConfigureHttpsContainer(environmentVariables, DockerPorts.ConfigServicePort);
        (String imageName, Boolean useLatest) imageDetails = this.GetRequiredImageDetails(ContainerType.ConfigurationService);
        ContainerBuilder container = new ContainerBuilder(imageDetails.imageName)
            .WithName(this.ConfigServiceContainerName)
            .WithEnvironment(environmentVariables)
            .MountHostFolder(this.HostTraceFolder)
            .WithPortBinding(DockerPorts.ConfigServicePort, true);

        return this.MountIntegrationTestCertificate(container);
    }

    public virtual ContainerBuilder SetupMessagingServiceContainer(){
        this.Trace("About to Start Messaging Service Container");

        Dictionary<String, String> environmentVariables = new();
        environmentVariables.Add("AppSettings:EmailProxy","Integration");
        environmentVariables.Add("AppSettings:SMSProxy","Integration");
        environmentVariables.Add("AppSettings:InternalSubscriptionService","false");

        Dictionary<String, String> additionalEnvironmentVariables = this.GetAdditionalVariables(ContainerType.MessagingService);

        foreach (KeyValuePair<String, String> additionalEnvironmentVariable in additionalEnvironmentVariables)
        {
            environmentVariables.Add(additionalEnvironmentVariable.Key, additionalEnvironmentVariable.Value);
        }

        this.ConfigureHttpsContainer(environmentVariables, DockerPorts.MessagingServicePort);

        (String imageName, Boolean useLatest) imageDetails = this.GetRequiredImageDetails(ContainerType.MessagingService);

        ContainerBuilder messagingServiceContainer = new ContainerBuilder(imageDetails.imageName).WithName(this.MessagingServiceContainerName) // similar to WithName()
                                                                                                 .WithEnvironment(environmentVariables)
                                                                                                 .MountHostFolder(this.HostTraceFolder);

        messagingServiceContainer = messagingServiceContainer
            .WithPortBinding(DockerPorts.MessagingServicePort, true);

        messagingServiceContainer = this.MountIntegrationTestCertificate(messagingServiceContainer);
        
        return messagingServiceContainer;
    }

    protected IntegrationTestCertificate? IntegrationTestCertificate;

    public virtual ContainerBuilder SetupSecurityServiceContainer()
    {
        this.Trace("About to Start Security Container");

        if (this.IntegrationTestCertificate is null)
        {
            throw new InvalidOperationException("Integration test certificate was not initialised before container setup.");
        }

        Dictionary<String, String> environmentVariables = this.GetCommonEnvironmentVariables();
        environmentVariables.Add("ServiceOptions:PublicOrigin", $"https://{this.SecurityServiceContainerName}:{DockerPorts.SecurityServicePort}");
        environmentVariables.Add("ServiceOptions:IssuerUrl", $"https://{this.SecurityServiceContainerName}:{DockerPorts.SecurityServicePort}");
        environmentVariables.Add("ASPNETCORE_ENVIRONMENT", "IntegrationTest");
        //environmentVariables.Add("urls", $"https://*:{DockerPorts.SecurityServiceDockerPort}");
        //environmentVariables.Add("ServiceOptions:KestrelOptions:Path", this.IntegrationTestCertificate.GetContainerCertificatePath());
        //environmentVariables.Add("ServiceOptions:KestrelOptions:Password", this.IntegrationTestCertificate.Password);
        environmentVariables.Add("ServiceOptions:PasswordOptions:RequiredLength", "6");
        environmentVariables.Add("ServiceOptions:PasswordOptions:RequireDigit", "false");
        environmentVariables.Add("ServiceOptions:PasswordOptions:RequireUpperCase", "false");
        environmentVariables.Add("ServiceOptions:UserOptions:RequireUniqueEmail", "false");
        environmentVariables.Add("ServiceOptions:SignInOptions:RequireConfirmedEmail", "false");
        environmentVariables.Add("ServiceOptions:ManagementBootstrap:Enabled", "true");
        environmentVariables.Add("ServiceOptions:ManagementBootstrap:ClientId", "management-bootstrap");
        environmentVariables.Add("ServiceOptions:ManagementBootstrap:ClientSecret", "management-bootstrap-secret");
        environmentVariables.Add("ServiceOptions:OAuth:LegacyGrantTypeClients:password:0", "merchantClient");
        environmentVariables.Add("ServiceOptions:OAuth:LegacyGrantTypeClients:hybrid:0", "testclient2");
        environmentVariables.Add("ServiceOptions:OAuth:EnableLegacyGrantTypes", "true");
        environmentVariables.Add("ConnectionStrings:PersistedGrantDbContext", this.SetConnectionString($"PersistedGrantStore-{this.TestId}", this.UseSecureSqlServerDatabase));
        environmentVariables.Add("ConnectionStrings:ConfigurationDbContext", this.SetConnectionString($"Configuration-{this.TestId}", this.UseSecureSqlServerDatabase));
        environmentVariables.Add("ConnectionStrings:AuthenticationDbContext", this.SetConnectionString($"Authentication-{this.TestId}", this.UseSecureSqlServerDatabase));

        environmentVariables = this.BuildEnvironmentVariables(ContainerType.SecurityService, environmentVariables);
        return this.CreateApplicationContainerBuilder(
            ContainerType.SecurityService, this.SecurityServiceContainerName, environmentVariables);
    }

        this.ConfigureHttpsContainer(environmentVariables, DockerPorts.SecurityServicePort);

        var imageDetails = this.GetRequiredImageDetails(ContainerType.SecurityService);

        ContainerBuilder securityServiceContainer = new ContainerBuilder(imageDetails.imageName)
            .WithName(this.SecurityServiceContainerName)
            .WithEnvironment(environmentVariables)
            .MountHostFolder(this.HostTraceFolder);
        //.MountHostFolder(this.IntegrationTestCertificate.CertificateDirectory, this.IntegrationTestCertificate.ContainerCertificateDirectory);            
        securityServiceContainer = this.MountIntegrationTestCertificate(securityServiceContainer);

        Int32? hostPort = this.GetHostPort(ContainerType.SecurityService);
        if (hostPort is null or <= 0) {
            securityServiceContainer = securityServiceContainer.WithPortBinding(DockerPorts.SecurityServicePort, true);
        }
        else {
            securityServiceContainer = securityServiceContainer.WithPortBinding(DockerPorts.SecurityServicePort, hostPort.Value);
        }

    public virtual ContainerBuilder ConfigureSqlContainer()
    {
        this.Trace("About to start SQL Server Container");
        Dictionary<String, String> environmentVariables = new()
        {
            ["ACCEPT_EULA"] = "Y",
            ["SA_PASSWORD"] = this.SqlCredentials.password
        };
        return this.CreateContainerBuilder(ContainerType.SqlServer, this.SqlServerContainerName, environmentVariables);
    }

    public virtual ContainerBuilder SetupTestHostContainer(){
        this.Trace("About to Start Test Hosts Container");

        Dictionary<String, String> environmentVariables = new();
        environmentVariables.Add("ConnectionStrings:TestBankReadModel", this.SetConnectionString("TestBankReadModel", this.UseSecureSqlServerDatabase));
        environmentVariables.Add("ConnectionStrings:PataPawaReadModel", this.SetConnectionString("PataPawaReadModel", this.UseSecureSqlServerDatabase));
        environmentVariables.Add("ConnectionStrings:AgencyBankingReadModel", this.SetConnectionString("AgencyBankingReadModel", this.UseSecureSqlServerDatabase));
        environmentVariables.Add("ASPNETCORE_ENVIRONMENT","IntegrationTest");

        environmentVariables = this.BuildEnvironmentVariables(ContainerType.TestHost, environmentVariables);
        if (!this.UseHttpsForTestHost)
        {
            // HTTP is explicitly selected for integration test hosts.
#pragma warning disable S5332
            environmentVariables["urls"] = $"http://*:{DockerPorts.TestHostPort}";
#pragma warning restore S5332
            return this.CreateContainerBuilder(ContainerType.TestHost, this.TestHostContainerName, environmentVariables)
                .MountHostFolder(this.HostTraceFolder);
        }
        return this.CreateApplicationContainerBuilder(
            ContainerType.TestHost, this.TestHostContainerName, environmentVariables);
    }

    /// <summary>Set to false for scenarios using the HTTP TestHosts endpoint.</summary>
    protected virtual Boolean UseHttpsForTestHost => true;

    public virtual ContainerBuilder SetupEstateReportingContainer()
    {
        this.Trace("About to Start Estate Reporting Container");

        Dictionary<String, String> environmentVariables = new();

        environmentVariables = this.BuildEnvironmentVariables(ContainerType.EstateReporting, environmentVariables);
        return this.CreateApplicationContainerBuilder(
            ContainerType.EstateReporting, this.EstateReportingContainerName, environmentVariables);
    }

        this.ConfigureHttpsContainer(environmentVariables, DockerPorts.EstateReportingPort);

        (String imageName, Boolean useLatest) imageDetails = this.GetRequiredImageDetails(ContainerType.EstateReporting);

        ContainerBuilder estateReportingContainer = new ContainerBuilder(imageDetails.imageName)
            .WithName(this.EstateReportingContainerName)  // similar to WithName()
            .WithEnvironment(environmentVariables)
            .MountHostFolder(this.HostTraceFolder)
            .WithPortBinding(DockerPorts.EstateReportingPort, true);

        estateReportingContainer = this.MountIntegrationTestCertificate(estateReportingContainer);

        return estateReportingContainer;
    }

    public virtual async Task<INetwork> SetupTestNetwork(String networkName = null,
                                                    Boolean reuseIfExists = false){
        networkName = String.IsNullOrEmpty(networkName) ? $"testnw{this.TestId:N}" : networkName;
        NetworkBuilder networkService = new NetworkBuilder().WithName(networkName).WithReuse(reuseIfExists).WithLabel("reuse-id", networkName);
        
        return networkService.Build();
    }

    public virtual ContainerBuilder SetupTransactionProcessorAclContainer(){
        this.Trace("About to Start Transaction Processor ACL Container");

        Dictionary<String, String> environmentVariables = new();

        environmentVariables = this.BuildEnvironmentVariables(ContainerType.TransactionProcessorAcl, environmentVariables);
        return this.CreateApplicationContainerBuilder(
            ContainerType.TransactionProcessorAcl, this.TransactionProcessorAclContainerName, environmentVariables);
    }

        this.ConfigureHttpsContainer(environmentVariables, DockerPorts.TransactionProcessorAclPort);

        (String imageName, Boolean useLatest) imageDetails = this.GetRequiredImageDetails(ContainerType.TransactionProcessorAcl);

        ContainerBuilder transactionProcessorACLContainer = new ContainerBuilder(imageDetails.imageName)
            .WithName(this.TransactionProcessorAclContainerName)  // similar to WithName()
            .WithEnvironment(environmentVariables)
            .MountHostFolder(this.HostTraceFolder)
            .WithPortBinding(DockerPorts.TransactionProcessorAclPort, true);

        transactionProcessorACLContainer = this.MountIntegrationTestCertificate(transactionProcessorACLContainer);

        return transactionProcessorACLContainer;
    }

    public virtual ContainerBuilder SetupTransactionProcessorContainer(){
        this.Trace("About to Start Transaction Processor Container");

        Dictionary<String, String> environmentVariables = new();
        environmentVariables.Add("AppSettings:SubscriptionFilter","TransactionProcessor");
        String testHostScheme = this.UseHttpsForTestHost ? Uri.UriSchemeHttps : Uri.UriSchemeHttp;
        environmentVariables.Add("OperatorConfiguration:Safaricom:Url", $"{testHostScheme}://{this.TestHostContainerName}:{DockerPorts.TestHostPort}/api/safaricom");
        environmentVariables.Add($"OperatorConfiguration:PataPawaPostPay:Url", $"{testHostScheme}://{this.TestHostContainerName}:{DockerPorts.TestHostPort}/PataPawaPostPayService/basichttp");
        environmentVariables.Add($"OperatorConfiguration:PataPawaPrePay:Url", $"{testHostScheme}://{this.TestHostContainerName}:{DockerPorts.TestHostPort}/api/patapawaprepay");
        environmentVariables.Add($"OperatorConfiguration:AgencyBanking:Url", $"{testHostScheme}://{this.TestHostContainerName}:{DockerPorts.TestHostPort}/api/agencybanking");
        environmentVariables.Add("ConnectionStrings:TransactionProcessorReadModel", this.SetConnectionString("TransactionProcessorReadModel", this.UseSecureSqlServerDatabase));

        environmentVariables = this.BuildEnvironmentVariables(ContainerType.TransactionProcessor, environmentVariables);
        return this.CreateApplicationContainerBuilder(
            ContainerType.TransactionProcessor, this.TransactionProcessorContainerName, environmentVariables);
    }

        this.ConfigureHttpsContainer(environmentVariables, DockerPorts.TransactionProcessorPort);

        (String imageName, Boolean useLatest) imageDetails = this.GetRequiredImageDetails(ContainerType.TransactionProcessor);

        ContainerBuilder transactionProcessorContainer = new ContainerBuilder(imageDetails.imageName)
            .WithName(this.TransactionProcessorContainerName)  // similar to WithName()
            .WithEnvironment(environmentVariables)
            .MountHostFolder(this.HostTraceFolder)
            .WithPortBinding(DockerPorts.TransactionProcessorPort, true);

        transactionProcessorContainer = this.MountIntegrationTestCertificate(transactionProcessorContainer);

        return transactionProcessorContainer;
    }

    public abstract Task StartContainersForScenarioRun(String scenarioName,
                                                       DockerServices dockerServices,
                                                       CancellationToken cancellationToken);

    public abstract Task StopContainersForScenarioRun(DockerServices sharedDockerServices);

    private String GetSqlTestConnectionString(IContainer container)
    {
        UInt16 port = container.GetMappedPublicPort(DockerPorts.SqlServerDockerPort);
        SqlConnectionStringBuilder connectionString = new()
        {
            DataSource = $"127.0.0.1,{port}",
            InitialCatalog = "master",
            UserID = this.SqlCredentials.usename,
            Password = this.SqlCredentials.password,
            Encrypt = false
        };
        return connectionString.ConnectionString;
    }

    [Obsolete("Use the CheckSqlConnection overload with a cancellation token instead.")]
    protected void CheckSqlConnection(IContainer databaseServerContainer) =>
        this.CheckSqlConnection(databaseServerContainer, CancellationToken.None).GetAwaiter().GetResult();

    protected async Task CheckSqlConnection(IContainer container, CancellationToken cancellationToken)
    {
        await using SqlConnection connection = new(this.GetSqlTestConnectionString(container));
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using SqlCommand command = connection.CreateCommand();
        command.CommandText = "SELECT 1;";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    protected virtual KurrentDBClientSettings ConfigureKurrentDbSettings(String username = "admin", String password="changeit"){
        String connectionString = $"esdb://{username}:{password}@127.0.0.1:{this.KurrentDbHttpPort}";
        
        connectionString = this.IsSecureKurrentDb switch{
            true => $"{connectionString}?tls=true&tlsVerifyCert=false",
            _ => $"{connectionString}?tls=false&tlsVerifyCert=false"
        };
        
        return KurrentDBClientSettings.Create(connectionString);
    }

    protected virtual async Task CreatePersistentSubscription((String streamName, String groupName, Int32 maxRetryCount) subscription){
        KurrentDBPersistentSubscriptionsClient client = new(this.ConfigureKurrentDbSettings());
        
        PersistentSubscriptionSettings settings = new(resolveLinkTos:true, StreamPosition.Start, maxRetryCount:subscription.maxRetryCount);
        this.Trace($"Creating persistent subscription Group [{subscription.groupName}] Stream [{subscription.streamName}] Retry Count [{subscription.maxRetryCount}]");
        await client.CreateToStreamAsync(subscription.streamName, subscription.groupName, settings);

        this.Trace($"Subscription Group [{subscription.groupName}] Stream [{subscription.streamName}] created");
    }

    public ISubscriptionServiceClient SubscriptionServiceClient;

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

    protected async Task DoSqlServerHealthCheck(
        IContainer containerService,
        CancellationToken cancellationToken){
        const int maxRetries = 10;
        SqlException? lastException = null;

        for (int attempt = 1; attempt <= maxRetries; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                this.Trace($"Connection attempt {attempt}");
                await this.CheckSqlConnection(containerService, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (SqlException ex)
            {
                lastException = ex;
                this.Logger.LogError(ex);

                if (attempt < maxRetries)
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
                }
            }
        }

        throw new ApplicationException(
            $"SQL Server did not accept a connection after {maxRetries} attempts.", lastException);
    }
    protected async Task DoEventStoreHealthCheck(CancellationToken cancellationToken){
        String scheme = this.IsSecureKurrentDb ? Uri.UriSchemeHttps : Uri.UriSchemeHttp;
        foreach (String endpoint in new[] { "ping", "info" })
        {
            String url = $"{scheme}://127.0.0.1:{this.KurrentDbHttpPort}/{endpoint}";
            try
            {
                await Retry.For(async token =>
                {
                    token.ThrowIfCancellationRequested();
                    using HttpResponseMessage response = await KurrentDbHealthCheckClient.GetAsync(url, token).ConfigureAwait(false);
                    if (response.StatusCode != HttpStatusCode.OK)
                        throw new HttpRequestException($"KurrentDB returned {(Int32)response.StatusCode} from [{url}].");
                    if (endpoint == "info")
                        this.Trace(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
                }, cancellationToken,
                    endpoint == "ping" ? TimeSpan.FromSeconds(300) : null,
                    endpoint == "ping" ? TimeSpan.FromSeconds(30) : null).ConfigureAwait(false);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                throw new InvalidOperationException($"KurrentDB readiness check failed at [{url}].", exception);
            }
        }
    }

    private static HttpClient CreateKurrentDbHealthCheckClient()
    {
        HttpClientHandler httpClientHandler = new()
        {
            ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => true
        };

        HttpClient client = new(httpClientHandler);
        String authenticationString = "admin:changeit";
        String base64EncodedAuthenticationString = Convert.ToBase64String(Encoding.UTF8.GetBytes(authenticationString));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", base64EncodedAuthenticationString);
        return client;
    }

    protected async Task DoHealthCheck(
        ContainerType containerType,
        CancellationToken cancellationToken) =>
        await this.DoHttpHealthCheck(containerType, Uri.UriSchemeHttps, cancellationToken).ConfigureAwait(false);

    protected async Task DoHttpHealthCheck(
        ContainerType containerType,
        String scheme,
        CancellationToken cancellationToken)
    {
        if (!DockerServiceCatalog.TryGet(containerType, out _))
        {
            return;
        }

        if (scheme != Uri.UriSchemeHttp && scheme != Uri.UriSchemeHttps)
            throw new ArgumentException("Health check scheme must be http or https.", nameof(scheme));

        Int32 hostPort = this.GetHostPort(containerType) ?? 0;

        String healthCheckUri = $"{scheme}://127.0.0.1:{hostPort}/healthui";

        await Retry.For(async cancellationToken => {
            cancellationToken.ThrowIfCancellationRequested();
            this.Trace($"About to do health check for {containerType} at [{healthCheckUri}]");

            Result<String> healthCheckResult;
            try
            {
                healthCheckResult = await this.HealthCheckClient.PerformHealthCheck(
                    scheme,
                    "127.0.0.1",
                    hostPort,
                    cancellationToken);
            }
            catch (HttpRequestException exception)
            {
                this.Trace($"Health check request for {containerType} at [{healthCheckUri}] failed: {exception}");
                throw new InvalidOperationException(
                    $"Health check request for {containerType} at [{healthCheckUri}] failed: {exception.Message}",
                    exception);
            }

            if (healthCheckResult.Value is Success<String> success) {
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

    protected void Error(String message, Exception ex){
        if (this.Logger.IsInitialised){
            this.Logger.LogError($"{this.TestId}|{message}", ex);
        }
    }
    
    protected virtual Int32? KurrentDbConnectionDeadlineMilliseconds => null;

    protected virtual String GenerateKurrentDbConnectionString(String userName = "admin", String password = "changeit"){
        String eventStoreAddress = $"esdb://{userName}:{password}@{this.KurrentDbContainerName}:{DockerPorts.KurrentDbHttpPort}?tls=false";

        return eventStoreAddress;
    }

    protected virtual Int32 GetSecurityServicePort(){
        return DockerPorts.SecurityServicePort;
    }

    protected virtual List<String> GetRequiredProjections(){
        List<String> requiredProjections = [
            "MerchantAggregator.js",
            "MerchantBalanceCalculator.js",
            "MerchantBalanceProjection.js"
        ];

        return requiredProjections;
    }

    protected virtual async Task LoadEventStoreProjections(CancellationToken cancellationToken){
        //Start our Continuous Projections - we might decide to do this at a different stage, but now lets try here
        String projectionsFolder = "projections/continuous";

        if (!String.IsNullOrWhiteSpace(projectionsFolder))
        {
            DirectoryInfo di = new(projectionsFolder);

            if (di.Exists)
            {
                IReadOnlyList<FileInfo> files = this.GetProjectionFiles();
                var requiredProjections = this.GetRequiredProjections();
                KurrentDBProjectionManagementClient projectionClient = new(this.ConfigureKurrentDbSettings());
                List<String> projectionNames = new();

                foreach (FileInfo file in files)
                {
                    if (!requiredProjections.Contains(file.Name))
                        continue;

                    String projection = await BaseDockerHelper.RemoveProjectionTestSetup(file);
                    String projectionName = file.Name.Replace(".js", String.Empty);


                    this.Trace($"Creating projection [{projectionName}] from file [{file.FullName}]");
                    await this.CreateContinuousProjection(projectionClient, projectionName, projection, cancellationToken)
                        .ConfigureAwait(false);

                    projectionNames.Add(projectionName);
                    this.Trace($"Projection [{projectionName}] created");
                }

                // Now check the create status of each
                foreach (String projectionName in projectionNames)
                {
                    await Retry.For(async cancellationToken =>
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        ProjectionDetails projectionDetails = await this.GetProjectionStatus(
                                projectionClient,
                                projectionName,
                                cancellationToken)
                            .ConfigureAwait(false);

                        if (IsTerminalProjectionStatus(projectionDetails.Status))
                        {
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

    protected virtual IReadOnlyList<FileInfo> GetProjectionFiles()
    {
        return new DirectoryInfo("projections/continuous").GetFiles();
    }

    protected virtual Task CreateContinuousProjection(
        KurrentDBProjectionManagementClient projectionClient,
        String projectionName,
        String projection,
        CancellationToken cancellationToken)
    {
        return projectionClient.CreateContinuousAsync(
            projectionName,
            projection,
            trackEmittedStreams: true,
            cancellationToken: cancellationToken);
    }

    protected virtual Task<ProjectionDetails> GetProjectionStatus(
        KurrentDBProjectionManagementClient projectionClient,
        String projectionName,
        CancellationToken cancellationToken)
    {
        return projectionClient.GetStatusAsync(
            projectionName,
            cancellationToken: cancellationToken);
    }

    private static Boolean IsTerminalProjectionStatus(String status)
    {
        return String.Equals(status, "Faulted", StringComparison.OrdinalIgnoreCase)
               || String.Equals(status, "Stopped", StringComparison.OrdinalIgnoreCase)
               || String.Equals(status, "Completed", StringComparison.OrdinalIgnoreCase)
               || String.Equals(status, "Aborted", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class TerminalProjectionException : InvalidOperationException
    {
        public TerminalProjectionException(String message)
            : base(message)
        {
        }
    }

    //protected virtual void SetAdditionalVariables(ContainerType containerType, List<String> variableList){
    //    this.AdditionalVariables.SingleOrDefault(a => a.Key == containerType).Value.AddRange(variableList);
    //}

    protected virtual String SetConnectionString(String databaseName,
                                                 Boolean isSecure = false){
        String encryptValue = String.Empty;
        if (!isSecure){
            encryptValue = ";Encrypt=False";
        }

        String scenarioDatabaseName = GetScenarioDatabaseName(
            databaseName,
            this.TestId,
            this.SharedSqlServerFixture is not null);

        String connectionString =
            $"server={this.SqlServerContainerName},1433;user id={this.SqlCredentials.usename};password={this.SqlCredentials.password};database={scenarioDatabaseName}{encryptValue}";
        
        return connectionString;
    }

    protected async Task SeedConfigurationServiceAsync(CancellationToken cancellationToken)
    {
        String seedFile = Path.Combine(AppContext.BaseDirectory, "Sql", "ConfigurationServiceSeed.sql");
        if (!File.Exists(seedFile))
        {
            throw new FileNotFoundException("Configuration Service seed SQL file was not copied to the integration test output directory.", seedFile);
        }

        String databaseName = GetScenarioDatabaseName(
            $"ConfigurationService-{this.TestId}",
            this.TestId,
            this.SharedSqlServerFixture is not null);
        SqlConnectionStringBuilder connectionString = new(this.SetConnectionString(databaseName, this.UseSecureSqlServerDatabase))
        {
            DataSource = $"127.0.0.1,{this.SqlServerPort}"
        };

        String sql = await File.ReadAllTextAsync(seedFile, cancellationToken).ConfigureAwait(false);
        String[] batches = Regex.Split(
            sql,
            @"^\s*GO\s*(?:--.*)?$",
            RegexOptions.Multiline | RegexOptions.IgnoreCase,
            TimeSpan.FromSeconds(2));
        await using SqlConnection connection = new(connectionString.ConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using SqlTransaction transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            foreach (String batch in batches.Where(batch => !String.IsNullOrWhiteSpace(batch)))
            {
                await using SqlCommand command = new(batch, connection, transaction);
                command.CommandTimeout = 120;
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            this.Trace("Configuration Service test seed SQL completed");
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    protected static String GetScenarioDatabaseName(
        String databaseName,
        Guid testId,
        Boolean sharedSqlServer)
    {
        if (sharedSqlServer == false || databaseName == "master")
        {
            return databaseName;
        }

        String compactSuffix = $"-{testId:N}";
        if (databaseName.EndsWith(compactSuffix, StringComparison.OrdinalIgnoreCase))
        {
            return databaseName;
        }

        String dashedSuffix = $"-{testId:D}";
        return databaseName.EndsWith(dashedSuffix, StringComparison.OrdinalIgnoreCase)
            ? $"{databaseName[..^dashedSuffix.Length]}{compactSuffix}"
            : $"{databaseName}{compactSuffix}";
    }

    
    protected static DockerServices GetServicesForStartup(
        DockerServices requiredServices,
        Boolean hasSharedSqlServer)
    {
        return hasSharedSqlServer
            ? requiredServices & ~DockerServices.SqlServer
            : requiredServices;
    }

    protected static Boolean RequiresConfigurationServiceAddress(DockerServices service) =>
        service != DockerServices.KurrentDb && service != DockerServices.SqlServer;

    protected virtual DockerReadiness GetReadinessPolicy(DockerServices service) =>
        service == DockerServices.TestHost && !this.UseHttpsForTestHost
            ? DockerReadiness.HttpHealth
            : DockerServiceCatalog.Get(service).Readiness;

    internal DockerReadiness ResolveReadinessPolicy(DockerServices service, Boolean skipHealthChecks)
    {
        _ = DockerServiceCatalog.Get(service);
        if (skipHealthChecks)
            return DockerReadiness.None;

        DockerReadiness policy = this.GetReadinessPolicy(service);
        if (!Enum.IsDefined(policy))
            throw new InvalidOperationException($"Unknown readiness policy [{policy}] for [{service}].");
        return policy;
    }

    protected Task<IContainer> StartContainer2(
        Func<ContainerBuilder> buildContainerFunc,
        List<INetwork> networkServices,
        DockerServices dockerService,
        CancellationToken cancellationToken) =>
        this.StartContainer2(buildContainerFunc, networkServices, dockerService, cancellationToken, this.SkipHealthChecks);

    /// <summary>
    /// Override for services whose reused containers are managed by an external owner.
    /// Borrowed containers remain tracked until released with ReleaseBorrowedContainer.
    /// </summary>
    protected virtual DockerResourceOwnership GetContainerOwnership(DockerServices service) => DockerResourceOwnership.Owned;

    protected async Task<IContainer> StartContainer2(
        Func<ContainerBuilder> buildContainerFunc,
        List<INetwork> networkServices,
        DockerServices dockerService,
        CancellationToken cancellationToken,
        Boolean skipHealthChecks) => await this.StartContainer2(
            buildContainerFunc, networkServices, dockerService, cancellationToken, skipHealthChecks,
            this.GetContainerOwnership(dockerService)).ConfigureAwait(false);

    /// <summary>Use Borrowed for reused containers managed by an external owner.</summary>
    protected async Task<IContainer> StartContainer2(
        Func<ContainerBuilder> buildContainerFunc,
        List<INetwork> networkServices,
        DockerServices dockerService,
        CancellationToken cancellationToken,
        Boolean skipHealthChecks,
        DockerResourceOwnership ownership){
        if ((this.RequiredDockerServices & dockerService) != dockerService)
        {
            return default;
        }

        DockerServiceMetadata service = DockerServiceCatalog.Get(dockerService);
        DockerReadiness readiness = this.ResolveReadinessPolicy(dockerService, skipHealthChecks);
        IContainer builtContainer = default;
        Boolean containerStarted = false;

        try{

            await Retry.For(async cancellationToken =>
            {
                containerStarted = false;
                ContainerBuilder containerBuilder = buildContainerFunc();
                if (RequiresConfigurationServiceAddress(dockerService))
                {
                    containerBuilder = containerBuilder.WithEnvironment(
                        "CONFIG_SERVICE_URL",
                        $"https://{this.ConfigServiceContainerName}:{DockerPorts.ConfigServicePort}");
                }

                foreach (INetwork networkService in networkServices) {
                    containerBuilder = containerBuilder.WithNetwork(networkService);
                }

                builtContainer = containerBuilder.Build();
                this.RegisterContainer(dockerService, builtContainer, ownership);
                try
                {
                    await builtContainer.StartAsync(cancellationToken);
                    containerStarted = true;
                }
                catch (Exception startupException)
                {
                    await this.CaptureContainerLogs(builtContainer, cancellationToken);
                    if (ownership == DockerResourceOwnership.Owned)
                    {
                        this.MarkContainerForDisposal(builtContainer);
                        try
                        {
                            await this.CleanUpContainer(builtContainer).ConfigureAwait(false);
                            lock (this.ContainerStateLock)
                                this.Containers.RemoveAll(entry => ReferenceEquals(entry.Item2, builtContainer));
                        }
                        catch (Exception cleanupException)
                        {
                            throw new AggregateException("Container startup and cleanup failed.", startupException, cleanupException);
                        }
                    }
                    throw;
                }
            }, cancellationToken, exception => exception is not AggregateException && ownership == DockerResourceOwnership.Owned);

            this.Trace($"{dockerService} Container Started");
            
            //  Do a health check here
            ContainerType type = service.ContainerType;

            lock (this.ContainerStateLock)
            {
                this.SetHostPortForService(type, builtContainer);
            }

            if (readiness == DockerReadiness.None) {
                this.Trace($"Container [{buildContainerFunc.Method.Name}] health check skipped");
            }
                
            else {
             
                switch (readiness)
                {
                    case DockerReadiness.KurrentDb:
                         await DoEventStoreHealthCheck(cancellationToken);
                        break;
                    case DockerReadiness.Sql:
                         await DoSqlServerHealthCheck(builtContainer, cancellationToken);
                        break;
                    case DockerReadiness.HttpsHealth:
                         await this.DoHealthCheck(type, cancellationToken);
                        break;
                    case DockerReadiness.HttpHealth:
                        await this.DoHttpHealthCheck(type, Uri.UriSchemeHttp, cancellationToken);
                        break;
                    case DockerReadiness.None:
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(readiness), readiness, "Unknown readiness policy.");
                }
            }

            this.Trace($"Container [{buildContainerFunc.Method.Name}] started");

            return builtContainer;
        }
        catch (Exception ex){
            if (builtContainer is not null && containerStarted)
            {
                await this.CaptureContainerLogs(builtContainer, cancellationToken);
            }

            this.Error($"Error starting container [{buildContainerFunc.Method.Name}]", ex);
            throw;
        }
    }

    protected virtual async Task CaptureContainerLogs(
        IContainer container,
        CancellationToken cancellationToken)
    {
        try
        {
            (String stdout, String stderr) logs = await container.GetLogsAsync(
                DateTime.UtcNow.AddMinutes(-5),
                DateTime.UtcNow,
                timestampsEnabled: true,
                cancellationToken).ConfigureAwait(false);

            if (String.IsNullOrWhiteSpace(logs.stdout) == false)
            {
                this.Trace($"Container [{container.Name}] stdout:\n{logs.stdout}");
            }

            if (String.IsNullOrWhiteSpace(logs.stderr) == false)
            {
                this.Trace($"Container [{container.Name}] stderr:\n{logs.stderr}");
            }
        }
        catch (Exception logException)
        {
            this.Trace($"Unable to capture logs for container: {logException.Message}");
        }
    }

    private void SetHostPortForService(ContainerType type, IContainer startedContainer)
    {
        if (!DockerServiceCatalog.TryGet(type, out DockerServiceMetadata? service) || service is null)
        {
            throw new ArgumentOutOfRangeException(nameof(type), type, UnsupportedContainerTypeMessage);
        }

        Int32 port = startedContainer.GetMappedPublicPort(service.ContainerPort);
        switch (type)
        {
            case ContainerType.KurrentDb:
                Int32 port = GetPort(DockerPorts.KurrentDbHttpPort);
                KurrentDbHttpPort = port;
                if (IsSecureKurrentDb)
                    KurrentDbSecureHttpPort = port;
                break;

            case ContainerType.MessagingService: 
                MessagingServicePort = GetPort(DockerPorts.MessagingServicePort); 
                break;
            case ContainerType.SecurityService: 
                SecurityServicePort = GetPort(DockerPorts.SecurityServicePort);
                break;
            case ContainerType.CallbackHandler: 
                CallbackHandlerPort = GetPort(DockerPorts.CallbackHandlerPort); 
                break;
            case ContainerType.TestHost: 
                TestHostServicePort = GetPort(DockerPorts.TestHostPort);
                break;
            case ContainerType.TransactionProcessor:
                TransactionProcessorPort = GetPort(DockerPorts.TransactionProcessorPort); 
                break;
            case ContainerType.FileProcessor: 
                FileProcessorPort = GetPort(DockerPorts.FileProcessorPort); 
                break;
            case ContainerType.TransactionProcessorAcl: 
                TransactionProcessorAclPort = GetPort(DockerPorts.TransactionProcessorAclPort); 
                break;
            case ContainerType.ConfigurationHost:
                ConfigHostPort = GetPort(DockerPorts.ConfigurationHostPort);
                break;
            case ContainerType.ConfigurationService:
                ConfigServicePort = GetPort(DockerPorts.ConfigServicePort);
                break;
            case ContainerType.EstateManagementUI:
                EstateManagementUiPort = GetPort(DockerPorts.EstateManagementUiPort);
                break;
            case ContainerType.SqlServer:
                SqlServerPort = GetPort(DockerPorts.SqlServerPort);
                break;
            case ContainerType.EstateReporting:
                EstateReportingPort = GetPort(DockerPorts.EstateReportingPort);
                break;
            case ContainerType.SubscriptionService:
                SubscriptionServicePort = GetPort(DockerPorts.SubscriptionServicePort);
                break;
            case ContainerType.MessagingService: this.MessagingServicePort = port; break;
            case ContainerType.SecurityService: this.SecurityServicePort = port; break;
            case ContainerType.CallbackHandler: this.CallbackHandlerPort = port; break;
            case ContainerType.TestHost: this.TestHostServicePort = port; break;
            case ContainerType.TransactionProcessor: this.TransactionProcessorPort = port; break;
            case ContainerType.FileProcessor: this.FileProcessorPort = port; break;
            case ContainerType.TransactionProcessorAcl: this.TransactionProcessorAclPort = port; break;
            case ContainerType.ConfigurationHost: this.ConfigHostPort = port; break;
            case ContainerType.ConfigurationService: this.ConfigServicePort = port; break;
            case ContainerType.EstateManagementUI: this.EstateManagementUiPort = port; break;
            case ContainerType.SqlServer: this.SqlServerPort = port; break;
            case ContainerType.EstateReporting: this.EstateReportingPort = port; break;
            case ContainerType.SubscriptionService: this.SubscriptionServicePort = port; break;
            default: throw new ArgumentOutOfRangeException(nameof(type), type, UnsupportedContainerTypeMessage);
        }
    }
    
    public void Trace(String traceMessage){
        if (this.Logger.IsInitialised){
            this.Logger.LogInformation($"{this.TestId}|{this.ScenarioName}|{traceMessage}");
        }
    }

    private static async Task<String> RemoveProjectionTestSetup(FileInfo file){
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


    /// <summary>
    /// Redacts the password portion of a connection string for safe logging.
    /// </summary>
    /// <param name="connString">The full connection string.</param>
    /// <returns>The connection string with the password replaced by [REDACTED]</returns>
    private string RedactConnectionString(string connString)
    {
        if (string.IsNullOrEmpty(connString))
            return connString;
        // Regex to match password=...; (case-insensitive)
        return System.Text.RegularExpressions.Regex.Replace(
            connString,
            @"(password\s*=\s*)([^;]*)(;?)",
            "$1[REDACTED]$3",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase
        );
    }

}
*/