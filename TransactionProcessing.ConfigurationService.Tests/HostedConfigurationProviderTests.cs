using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Shouldly;
using TransactionProcessing.ConfigurationService;
using Xunit;

namespace TransactionProcessing.ConfigurationService.Tests;

public sealed class HostedConfigurationProviderTests
{
    [Fact]
    public void AddConfigurationService_LoadsHierarchicalValuesAndRespectsProviderOrder()
    {
        using HttpClient client = new(new StubHandler(_ => JsonResponse("""{"Database":{"ConnectionString":"remote"},"Features":{"Enabled":true}}""")));
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:ConnectionString"] = "local",
                ["LocalOnly"] = "kept"
            })
            .AddConfigurationService(options =>
            {
                options.BaseAddress = new Uri("https://configuration.example/");
                options.ServiceId = "payments-api";
                options.ApiKey = "test-key";
                options.HttpClient = client;
                options.PollInterval = Timeout.InfiniteTimeSpan;
            })
            .Build();

        configuration["Database:ConnectionString"].ShouldBe("remote");
        configuration["Features:Enabled"].ShouldBe("True");
        configuration["LocalOnly"].ShouldBe("kept");
    }

    [Fact]
    public void AddConfigurationService_WhenRegisteredBeforeLocalSource_LocalValueWins()
    {
        using HttpClient client = new(new StubHandler(_ => JsonResponse("""{"Setting":"remote"}""")));
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddConfigurationService(options =>
            {
                options.BaseAddress = new Uri("https://configuration.example/");
                options.ServiceId = "service";
                options.ApiKey = "test-key";
                options.HttpClient = client;
                options.PollInterval = Timeout.InfiniteTimeSpan;
            })
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Setting"] = "local" })
            .Build();

        configuration["Setting"].ShouldBe("local");
    }

    [Fact]
    public void AddConfigurationService_InitialFailureThrowsSafeStartupError()
    {
        using HttpClient client = new(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable), "must-not-appear"));
        Action build = () => new ConfigurationBuilder()
            .AddConfigurationService(options =>
            {
                options.BaseAddress = new Uri("https://configuration.example/");
                options.ServiceId = "payments-api";
                options.ApiKey = "must-not-appear";
                options.HttpClient = client;
                options.PollInterval = Timeout.InfiniteTimeSpan;
            })
            .Build();

        InvalidOperationException exception = Should.Throw<InvalidOperationException>(build);
        exception.Message.ShouldContain("payments-api");
        exception.Message.ShouldNotContain("must-not-appear");
        exception.InnerException.ShouldBeOfType<HttpRequestException>().StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task Provider_PollsPublishedChangesAndReloadsConfiguration()
    {
        int requestCount = 0;
        TaskCompletionSource<string?> conditionalEtag = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using HttpClient client = new(new StubHandler(requestMessage =>
        {
            int request = Interlocked.Increment(ref requestCount);
            if (request == 1)
            {
                return JsonResponse("{\"Setting\":\"first\"}", "\"revision-1\"");
            }

            if (request == 2)
            {
                conditionalEtag.TrySetResult(requestMessage.Headers.IfNoneMatch.SingleOrDefault()?.Tag);
                return new HttpResponseMessage(HttpStatusCode.NotModified);
            }

            return JsonResponse("{\"Setting\":\"published\"}", "\"revision-2\"");
        }));
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddConfigurationService(options =>
            {
                options.BaseAddress = new Uri("https://configuration.example/");
                options.ServiceId = "payments-api";
                options.ApiKey = "test-key";
                options.HttpClient = client;
                options.PollInterval = TimeSpan.FromMilliseconds(20);
            })
            .Build();
        using IDisposable configurationDisposal = (IDisposable)configuration;
        TaskCompletionSource reloaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable subscription = ChangeToken.OnChange(configuration.GetReloadToken, () => reloaded.TrySetResult());
        ServiceCollection services = new();
        services.AddOptions<ProviderSettings>().Bind(configuration);
        using ServiceProvider serviceProvider = services.BuildServiceProvider();
        IOptionsMonitor<ProviderSettings> monitor = serviceProvider.GetRequiredService<IOptionsMonitor<ProviderSettings>>();
        TaskCompletionSource optionsChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable? optionsSubscription = monitor.OnChange((_, _) => optionsChanged.TrySetResult());

        await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        await optionsChanged.Task.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        (await conditionalEtag.Task.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken)).ShouldBe("\"revision-1\"");

        configuration["Setting"].ShouldBe("published");
        monitor.CurrentValue.Setting.ShouldBe("published");
        requestCount.ShouldBeGreaterThan(2);
    }

    [Fact]
    public async Task Provider_RefreshFailureKeepsLastGoodValues()
    {
        int requestCount = 0;
        TaskCompletionSource<Exception> refreshFailed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using HttpClient client = new(new StubHandler(_ =>
        {
            if (Interlocked.Increment(ref requestCount) == 1)
            {
                return JsonResponse("{\"Setting\":\"last-good\"}", "\"revision-1\"");
            }

            throw new HttpRequestException("transport unavailable");
        }));
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddConfigurationService(options =>
            {
                options.BaseAddress = new Uri("https://configuration.example/");
                options.ServiceId = "payments-api";
                options.ApiKey = "test-key";
                options.HttpClient = client;
                options.PollInterval = TimeSpan.FromMilliseconds(20);
                options.OnRefreshFailure = exception => refreshFailed.TrySetResult(exception);
            })
            .Build();
        using IDisposable configurationDisposal = (IDisposable)configuration;

        Exception failure = await refreshFailed.Task.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

        configuration["Setting"].ShouldBe("last-good");
        failure.Message.ShouldContain("payments-api");
        failure.Message.ShouldNotContain("last-good");
    }

    [Fact]
    public void AddConfigurationService_InitialCancellationIsPropagated()
    {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        using HttpClient client = new(new StubHandler(_ => JsonResponse("{}")));

        Action build = () => new ConfigurationBuilder()
            .AddConfigurationService(options =>
            {
                options.BaseAddress = new Uri("https://configuration.example/");
                options.ServiceId = "service";
                options.ApiKey = "test-key";
                options.HttpClient = client;
                options.InitialLoadCancellationToken = cancellation.Token;
                options.PollInterval = Timeout.InfiniteTimeSpan;
            })
            .Build();

        Should.Throw<OperationCanceledException>(build);
    }

    [Fact]
    public void AddConfigurationService_InitialRequestTimeoutIsReportedAsStartupFailure()
    {
        using HttpClient client = new(new SlowHandler());
        Action build = () => new ConfigurationBuilder()
            .AddConfigurationService(options =>
            {
                options.BaseAddress = new Uri("https://configuration.example/");
                options.ServiceId = "payments-api";
                options.ApiKey = "must-not-appear";
                options.HttpClient = client;
                options.RequestTimeout = TimeSpan.FromMilliseconds(25);
                options.PollInterval = Timeout.InfiniteTimeSpan;
            })
            .Build();

        InvalidOperationException exception = Should.Throw<InvalidOperationException>(build);
        exception.Message.ShouldContain("payments-api");
        exception.Message.ShouldNotContain("must-not-appear");
    }

    private static HttpResponseMessage JsonResponse(string json, string etag = "\"revision-1\"")
    {
        HttpResponseMessage response = new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        response.Headers.ETag = new(etag);
        return response;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory, string expectedApiKey = "test-key") : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.GetValues("X-Configuration-Key").Single().ShouldBe(expectedApiKey);
            request.RequestUri!.AbsolutePath.ShouldContain("/api/v1/configuration/");
            return Task.FromResult(responseFactory(request));
        }
    }

    private sealed class SlowHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK);
        }
    }

    private sealed class ProviderSettings
    {
        public string? Setting { get; set; }
    }
}
