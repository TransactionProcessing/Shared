using System.Text.Json;
using Microsoft.Extensions.Configuration;
using KurrentDB.Client;
using NLog;
using TransactionProcessing.Shared.DomainDrivenDesign.EventSourcing;
using TransactionProcessing.Shared.EventStore.Aggregate;
using TransactionProcessing.Shared.EventStore.EventStore;
using TransactionProcessing.Shared.General;
using TransactionProcessing.Shared.Logger;
using TransactionProcessing.Shared.Serialisation;
using TransactionProcessing.Shared.IntegrationTesting;
using NUnit.Framework;
using System.Linq;
using Shouldly;
using TransactionProcessing.UnionResults;

namespace TransactionProcessing.Shared.EventStoreContext.Tests;

[NonParallelizable]
public class EventStoreContextRetryIntegrationTests : IDisposable
{
    private readonly EventStoreDockerHelper EventStoreDockerHelper;

    public EventStoreContextRetryIntegrationTests()
    {
        NlogLogger logger = new();
        LogManager.Setup(b =>
        {
            b.SetupLogFactory(setup => setup.AddCallSiteHiddenAssembly(typeof(NlogLogger).Assembly));
            b.SetupLogFactory(setup => setup.AddCallSiteHiddenAssembly(typeof(TransactionProcessing.Shared.Logger.Logger).Assembly));
            b.LoadConfigurationFromFile("nlog.config");
        });

        logger.Initialise(LogManager.GetLogger("Reqnroll"), "Reqnroll");

        this.EventStoreDockerHelper = new() { Logger = logger };
        StringSerialiser.Initialise(new SystemTextJsonSerializer(new JsonSerializerOptions()));
        TypeMap.AddType<EstateCreatedEvent>("EstateCreatedEvent");
    }

    [Test]
    public async Task EventStoreContext_InsertEvents_RetriesAfterDockerOutage()
    {
        this.InitialiseRetryConfiguration();
        await this.EventStoreDockerHelper.StartContainers(false, nameof(this.EventStoreContext_InsertEvents_RetriesAfterDockerOutage), CancellationToken.None);

        TimeSpan deadline = TimeSpan.FromSeconds(5);
        IEventStoreContext context = this.CreateContext(false, deadline);
        context.TraceGenerated += (trace, logLevel) => TestContext.WriteLine($"[{logLevel}] {trace}");

        Guid aggregateId = Guid.NewGuid();
        String streamName = $"RetryStream-{aggregateId:N}";

        EstateCreatedEvent event1 = new(aggregateId, "Retry Estate");
        List<IDomainEvent> domainEvents = new() { event1 };

        IEventDataFactory factory = new EventDataFactory();
        List<EventData> events = factory.CreateEventDataList(domainEvents).ToList();

        Task restartTask = Task.Run(async () =>
        {
            await Task.Delay(2000);
            await this.EventStoreDockerHelper.UnpauseKurrentDbContainer();
        });

        await this.EventStoreDockerHelper.PauseKurrentDbContainer();

        try
        {
            Result insertEventResult = await context.InsertEvents(streamName, -1, events, CancellationToken.None);

            TestContext.WriteLine($"Insert success: {insertEventResult.IsSuccess()}; errors: {insertEventResult.GetErrorMessage()}");
            await restartTask;

            insertEventResult.IsSuccess().ShouldBeTrue();

            Result<List<ResolvedEvent>> readEventsResult = default;
            await Retry.For(async () =>
            {
                readEventsResult = await context.ReadEvents(streamName, 0, CancellationToken.None);
                var readEvents = readEventsResult.Value.ShouldBeOfType<Success<List<ResolvedEvent>>>().Value;
                readEvents.Count.ShouldBe(1);
            }, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(2));
        }
        finally
        {
            await restartTask;
        }
    }

    private IEventStoreContext CreateContext(Boolean secureEventStore, TimeSpan? deadline = null)
    {
        KurrentDBClientSettings settings = this.EventStoreDockerHelper.CreateEventStoreClientSettings(secureEventStore, deadline);
        return new EventStore.EventStore.EventStoreContext(settings, deadline);
    }

    private void InitialiseRetryConfiguration()
    {
        IConfigurationBuilder builder = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<String, String?>
        {
            ["AppSettings:GrpcRetryMaxAttempts"] = "10",
            ["AppSettings:GrpcRetryBaseDelayMilliseconds"] = "1000",
            ["AppSettings:GrpcRetryMaxDelayMilliseconds"] = "5000",
            ["AppSettings:GrpcRetryUseJitter"] = "false",
        });

        ConfigurationReader.Initialise(builder.Build());
    }

    public void Dispose()
    {
        ConfigurationReader.Initialise(new ConfigurationRoot(new List<IConfigurationProvider>()));
    }

    [OneTimeTearDown]
    public Task TearDown() =>
        this.EventStoreDockerHelper.StopContainersForScenarioRun(
            TransactionProcessing.Shared.IntegrationTesting.DockerServices.None);
}
