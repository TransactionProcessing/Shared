namespace TransactionProcessing.Shared.IntegrationTesting.TestContainers;

/// <summary>Readiness check to perform after a service container starts.</summary>
public enum DockerReadiness
{
    None,
    HttpsHealth,
    Sql,
    KurrentDb,
    HttpHealth
}
