using System;
using System.Collections.Generic;
using System.Linq;

namespace TransactionProcessing.Shared.IntegrationTesting.TestContainers;

internal enum DockerReadiness
{
    None,
    HttpsHealth,
    Sql,
    KurrentDb
}

internal sealed record DockerServiceMetadata(
    DockerServices Service,
    ContainerType ContainerType,
    String Image,
    Int32 ContainerPort,
    String NamePrefix,
    DockerReadiness Readiness,
    String? HealthServiceId = null,
    String? HealthServiceName = null);

internal static class DockerServiceCatalog
{
    // Keep service builders and startup order explicit in the helper.
    internal static IReadOnlyList<DockerServiceMetadata> Services { get; } =
    [
        new(DockerServices.SqlServer, ContainerType.SqlServer, "mcr.microsoft.com/mssql/server:2025-latest", DockerPorts.SqlServerDockerPort, "sqlserver", DockerReadiness.Sql),
        new(DockerServices.KurrentDb, ContainerType.KurrentDb, "kurrentplatform/kurrentdb:26.2.2", DockerPorts.KurrentDbHttpDockerPort, "kurrentdb", DockerReadiness.KurrentDb),
        new(DockerServices.MessagingService, ContainerType.MessagingService, "stuartferguson/messagingservice:master", DockerPorts.MessagingServiceDockerPort, "messaging", DockerReadiness.HttpsHealth, "messaging-service", "Messaging Service"),
        new(DockerServices.SecurityService, ContainerType.SecurityService, "stuartferguson/securityservice:master", DockerPorts.SecurityServiceDockerPort, "securityservice", DockerReadiness.HttpsHealth, "security-service", "Security Service"),
        new(DockerServices.CallbackHandler, ContainerType.CallbackHandler, "stuartferguson/callbackhandler:master", DockerPorts.CallbackHandlerDockerPort, "callbackhandler", DockerReadiness.HttpsHealth, "callback-handler", "Callback Handler"),
        new(DockerServices.TestHost, ContainerType.TestHost, "stuartferguson/testhosts:master", DockerPorts.TestHostPort, "testhosts", DockerReadiness.HttpsHealth, "test-hosts", "Test Hosts"),
        new(DockerServices.TransactionProcessor, ContainerType.TransactionProcessor, "stuartferguson/transactionprocessor:master", DockerPorts.TransactionProcessorDockerPort, "transaction", DockerReadiness.HttpsHealth, "transaction-processor", "Transaction Processor"),
        new(DockerServices.FileProcessor, ContainerType.FileProcessor, "stuartferguson/fileprocessor:master", DockerPorts.FileProcessorDockerPort, "fileprocessor", DockerReadiness.HttpsHealth, "file-processor", "File Processor"),
        new(DockerServices.TransactionProcessorAcl, ContainerType.TransactionProcessorAcl, "stuartferguson/transactionprocessoracl:master", DockerPorts.TransactionProcessorAclDockerPort, "transactionacl", DockerReadiness.HttpsHealth, "transaction-processor-acl", "Transaction Processor ACL"),
        new(DockerServices.ConfigurationHost, ContainerType.ConfigurationHost, "stuartferguson/mobileconfiguration:master", DockerPorts.ConfigHostDockerPort, "mobileconfighost", DockerReadiness.HttpsHealth, "mobile-configuration", "Mobile Configuration"),
        new(DockerServices.ConfigurationService, ContainerType.ConfigurationService, "stuartferguson/configurationservice:master", DockerPorts.ConfigServiceDockerPort, "configservice", DockerReadiness.HttpsHealth, "configuration-service", "Configuration Service"),
        new(DockerServices.EstateManagementUI, ContainerType.EstateManagementUI, "stuartferguson/estatemanagementui:master", DockerPorts.EstateManagementUIDockerPort, "estateadministrationui", DockerReadiness.HttpsHealth, "estate-management-ui", "Estate Management UI"),
        new(DockerServices.EstateReporting, ContainerType.EstateReporting, "stuartferguson/estatereportingapi:master", DockerPorts.EstateReportingDockerPort, "estatereporting", DockerReadiness.HttpsHealth, "estate-reporting-api", "Estate Reporting"),
        new(DockerServices.SubscriptionService, ContainerType.SubscriptionService, "stuartferguson/subscriptionservice:master", DockerPorts.SubscriptionServiceDockerPort, "subscriptionservice", DockerReadiness.None)
    ];

    private static readonly IReadOnlyDictionary<DockerServices, DockerServiceMetadata> ByService =
        Services.ToDictionary(service => service.Service);

    private static readonly IReadOnlyDictionary<ContainerType, DockerServiceMetadata> ByContainerType =
        Services.ToDictionary(service => service.ContainerType);

    private static readonly DockerServices SupportedServices =
        Services.Aggregate(DockerServices.None, (mask, service) => mask | service.Service);

    internal static void ValidateServices(DockerServices services)
    {
        DockerServices unknown = services & ~SupportedServices;
        if (unknown != DockerServices.None)
        {
            throw new ArgumentOutOfRangeException(nameof(services), services, $"Unknown Docker service flags: {unknown}.");
        }
    }

    internal static DockerServiceMetadata Get(DockerServices service) =>
        ByService.TryGetValue(service, out DockerServiceMetadata? metadata)
            ? metadata
            : throw new ArgumentOutOfRangeException(nameof(service), service, "Expected a single supported Docker service.");

    internal static Boolean TryGet(ContainerType type, out DockerServiceMetadata? metadata) =>
        ByContainerType.TryGetValue(type, out metadata);
}
