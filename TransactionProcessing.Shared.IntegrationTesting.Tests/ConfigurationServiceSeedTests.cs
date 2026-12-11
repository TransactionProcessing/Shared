using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NLog;
using NUnit.Framework;
using Shouldly;
using TransactionProcessing.Shared.IntegrationTesting;
using TransactionProcessing.Shared.IntegrationTesting.TestContainers;
using TransactionProcessing.Shared.Logger;

namespace TransactionProcessing.Shared.IntegrationTesting.Tests;

public sealed class ConfigurationServiceSeedTests
{
    private const string ServiceId = "SecurityService";

    private sealed class ConfigurationServiceDockerHelper : TestDockerHelper
    {
        public ConfigurationServiceDockerHelper()
        {
            this.SetImageDetails(ContainerType.ConfigurationService, ("configurationservice:latest", false));
        }

        public string SecurityServiceContainerNameForTesting => this.SecurityServiceContainerName;

        protected override Task LoadEventStoreProjections(CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    [Test]
    [Category("Docker")]
    public async Task Starts_seeds_and_reads_security_service_configuration()
    {
        CancellationToken cancellationToken = CancellationToken.None;
        ConfigurationServiceDockerHelper helper = new();
        NlogLogger logger = new();
        logger.Initialise(LogManager.GetLogger(nameof(ConfigurationServiceSeedTests)), nameof(ConfigurationServiceSeedTests));
        helper.Logger = logger;
        helper.UseSharedSqlServer(await Setup.GetSqlServerFixtureAsync().ConfigureAwait(false));

        try
        {
            await helper.StartContainersForScenarioRun(
                "ConfigurationServiceSeedTest",
                DockerServices.ConfigurationService,
                cancellationToken).ConfigureAwait(false);

            using HttpClientHandler handler = new()
            {
                CookieContainer = new CookieContainer(),
                UseCookies = true,
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            };
            using HttpClient client = new(handler)
            {
                BaseAddress = new Uri($"https://127.0.0.1:{helper.ConfigServicePort}/")
            };

            string adminUsername = Environment.GetEnvironmentVariable("CONFIG_ADMIN_USERNAME") ?? "integration-admin";
            string adminPassword = Environment.GetEnvironmentVariable("CONFIG_ADMIN_PASSWORD") ?? "integration-test-password";
            using HttpResponseMessage loginResponse = await client.PostAsJsonAsync(
                "api/v1/admin/login",
                new { username = adminUsername, password = adminPassword },
                cancellationToken).ConfigureAwait(false);
            loginResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

            using HttpResponseMessage createKeyResponse = await client.PostAsJsonAsync(
                $"api/v1/admin/services/{Uri.EscapeDataString(ServiceId)}/api-keys",
                new { name = "security-service-config-read-test" },
                cancellationToken).ConfigureAwait(false);
            createKeyResponse.StatusCode.ShouldBe(HttpStatusCode.Created);

            using JsonDocument keyResponse = JsonDocument.Parse(
                await createKeyResponse.Content.ReadAsStringAsync(cancellationToken)
                    .ConfigureAwait(false));
            string apiKey = keyResponse.RootElement.GetProperty("apiKey").GetString()
                ?? throw new InvalidOperationException("The Configuration Service did not return an API key.");

            using HttpRequestMessage getConfiguration = new(
                HttpMethod.Get,
                $"api/v1/configuration/{Uri.EscapeDataString(ServiceId)}");
            getConfiguration.Headers.Add("X-Configuration-Key", apiKey);

            using HttpResponseMessage configurationResponse = await client.SendAsync(
                getConfiguration,
                cancellationToken).ConfigureAwait(false);
            string configurationJson = await configurationResponse.Content
                .ReadAsStringAsync(cancellationToken)
                .ConfigureAwait(false);
            configurationResponse.StatusCode.ShouldBe(
                HttpStatusCode.OK,
                $"Configuration GET failed with {configurationResponse.StatusCode}: {configurationJson}");

            using JsonDocument configuration = JsonDocument.Parse(configurationJson);
            string formattedConfiguration = JsonSerializer.Serialize(
                configuration.RootElement,
                new JsonSerializerOptions { WriteIndented = true });

            TestContext.Progress.WriteLine($"SecurityService configuration returned by the endpoint:\n{formattedConfiguration}");

            string actualSecurityServiceUrl = configuration.RootElement
                .GetProperty("AppSettings")
                .GetProperty("SecurityService")
                .GetString()!;
            actualSecurityServiceUrl.ShouldBe(
                $"https://{helper.SecurityServiceContainerNameForTesting}:{DockerPorts.SecurityServiceDockerPort}");
        }
        finally
        {
            await helper.StopContainersForScenarioRun(DockerServices.None).ConfigureAwait(false);
        }
    }
}
