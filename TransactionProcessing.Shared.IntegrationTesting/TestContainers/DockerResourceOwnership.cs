namespace TransactionProcessing.Shared.IntegrationTesting.TestContainers;

/// <summary>Determines whether the scenario helper may stop or delete a resource.</summary>
public enum DockerResourceOwnership
{
    Owned,
    Borrowed
}
