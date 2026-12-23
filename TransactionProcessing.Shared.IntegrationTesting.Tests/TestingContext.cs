using TransactionProcessing.Shared.IntegrationTesting.Docker;

namespace TransactionProcessing.Shared.IntegrationTesting.Tests;

using Logger;

public class TestingContext
{
    public ILogger Logger { get; set; }
    public NewDockerHelper DockerHelper { get; set; }
    public TestingContext()
    {
    }
}