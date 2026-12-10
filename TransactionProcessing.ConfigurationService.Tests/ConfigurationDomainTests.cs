using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TransactionProcessing.ApiDefaults;
using Shouldly;
using TransactionProcessing.ConfigurationService.Hosting;
using Xunit;

namespace TransactionProcessing.ConfigurationService.Tests;

public sealed class ConfigurationDomainTests
{
    [Fact]
    public void ConfigurationJsonMerger_MergesObjectsInCallerOrderAndReplacesArraysAndNulls()
    {
        string merged = ConfigurationJsonMerger.Merge(
        [
            """{"Logging":{"Level":"Information","Sinks":["console"]},"Optional":"present"}""",
            """{"Logging":{"Level":"Debug","Sinks":["file"]},"Optional":null}"""
        ]);

        using JsonDocument document = JsonDocument.Parse(merged);
        document.RootElement.GetProperty("Logging").GetProperty("Level").GetString().ShouldBe("Debug");
        document.RootElement.GetProperty("Logging").GetProperty("Sinks").GetArrayLength().ShouldBe(1);
        document.RootElement.GetProperty("Logging").GetProperty("Sinks")[0].GetString().ShouldBe("file");
        document.RootElement.GetProperty("Optional").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public void ApiKeyHasher_StoresOnlyHashAndVerifiesRotatableKeyMaterial()
    {
        string key = ApiKeyHasher.Generate();
        string hash = ApiKeyHasher.Hash(key);

        hash.ShouldNotBe(key);
        ApiKeyHasher.Verify(key, hash).ShouldBeTrue();
        ApiKeyHasher.Verify("different-key", hash).ShouldBeFalse();
    }

    [Fact]
    public async Task SeedImport_PublishesInitialSnapshotAndIsIdempotent()
    {
        DbContextOptions<ConfigurationServiceDbContext> options = new DbContextOptionsBuilder<ConfigurationServiceDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using ConfigurationServiceDbContext database = new(options);
        ConfigurationOperations operations = new(database);
        SeedBundle seed = new("initial", [new SeedService("payments", "Payments", [
            new SeedLayer("base", LayerScope.Shared, "{\"Root\":{\"A\":1,\"B\":2}}", 5),
            new SeedLayer("environment", LayerScope.Instance, "{\"Root\":{\"B\":3}}", 10),
            new SeedLayer("service", LayerScope.Service, "{\"Root\":{\"C\":4}}", 0)
        ])]);

        SeedImportResult first = await operations.ImportSeedAsync(seed, "bootstrap", TestContext.Current.CancellationToken);
        SeedImportResult second = await operations.ImportSeedAsync(seed with { ChangeNote = "ignored" }, "bootstrap", TestContext.Current.CancellationToken);

        first.AlreadyImported.ShouldBeFalse();
        first.CreatedApiKeys.Count.ShouldBe(1);
        second.AlreadyImported.ShouldBeTrue();
        using JsonDocument published = JsonDocument.Parse((await database.PublishedConfigurations.SingleAsync(TestContext.Current.CancellationToken)).JsonDocument);
        JsonElement root = published.RootElement.GetProperty("Root");
        root.GetProperty("A").GetInt32().ShouldBe(1);
        root.GetProperty("B").GetInt32().ShouldBe(3);
        root.GetProperty("C").GetInt32().ShouldBe(4);
        (await database.Revisions.CountAsync(TestContext.Current.CancellationToken)).ShouldBe(1);
    }

    [Fact]
    public async Task RuntimeEndpoint_UsesScopedKeyAndSupportsEtagPolling()
    {
        string databaseName = Guid.NewGuid().ToString();
        DbContextOptions<ConfigurationServiceDbContext> databaseOptions = new DbContextOptionsBuilder<ConfigurationServiceDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;
        string runtimeKey;
        await using (ConfigurationServiceDbContext database = new(databaseOptions))
        {
            SeedImportResult seed = await new ConfigurationOperations(database).ImportSeedAsync(new SeedBundle("test-seed", [
                new SeedService("payments", "Payments", [new SeedLayer("defaults", LayerScope.Service, "{\"Value\":\"published\"}", 0)])
            ]), "bootstrap", TestContext.Current.CancellationToken);
            runtimeKey = seed.CreatedApiKeys.Single().ApiKey;
        }

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.UseTestServer();
        builder.Services.AddDbContext<ConfigurationServiceDbContext>(options => options.UseInMemoryDatabase(databaseName));
        builder.Services.AddScoped<ConfigurationOperations>();
        builder.Services.AddApiDefaults();
        builder.Services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(
            new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        builder.Services.AddAuthentication("test-cookie").AddCookie("test-cookie");
        builder.Services.AddAuthorization();
        WebApplication app = builder.Build();
        await using (app)
        {
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapConfigurationApi();
            await app.StartAsync(TestContext.Current.CancellationToken);
            using HttpClient client = app.GetTestClient();
            client.DefaultRequestHeaders.Add("X-Configuration-Key", runtimeKey);

            using HttpResponseMessage first = await client.GetAsync("/api/v1/configuration/payments", TestContext.Current.CancellationToken);
            first.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
            (await first.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("{\"Value\":\"published\"}");
            string etag = first.Headers.ETag!.ToString();
            using HttpRequestMessage poll = new(HttpMethod.Get, "/api/v1/configuration/payments");
            poll.Headers.IfNoneMatch.ParseAdd(etag);
            using HttpResponseMessage unchanged = await client.SendAsync(poll, TestContext.Current.CancellationToken);
            unchanged.StatusCode.ShouldBe(System.Net.HttpStatusCode.NotModified);

            using HttpResponseMessage wrongService = await client.GetAsync("/api/v1/configuration/other-service", TestContext.Current.CancellationToken);
            wrongService.StatusCode.ShouldBe(System.Net.HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task PublishEnvironment_ActivatesDraftsAndRestoreCreatesANewRevision()
    {
        DbContextOptions<ConfigurationServiceDbContext> options = new DbContextOptionsBuilder<ConfigurationServiceDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using ConfigurationServiceDbContext database = new(options);
        ConfigurationOperations operations = new(database);
        SeedBundle seed = new("seed-revisions", [new SeedService("payments", "Payments", [
            new SeedLayer("values", LayerScope.Service, "{\"Setting\":\"first\"}", 0)
        ])]);
        await operations.ImportSeedAsync(seed, "seed", TestContext.Current.CancellationToken);
        ConfigurationLayer layer = await database.Layers.SingleAsync(candidate => candidate.Name == "Environment", TestContext.Current.CancellationToken);

        await operations.UpdateLayerAsync(layer.Id, new LayerUpdateInput(null, "{\"Setting\":\"draft\"}", true, "stage change"), "operator", TestContext.Current.CancellationToken);
        (await database.PublishedConfigurations.SingleAsync(TestContext.Current.CancellationToken)).JsonDocument.ShouldBe("{\"Setting\":\"first\"}");
        IReadOnlyList<PublishedConfiguration> published = await operations.PublishEnvironmentAsync("instance", "operator", "publish change", TestContext.Current.CancellationToken);

        published.Count.ShouldBe(1);
        (await database.PublishedConfigurations.SingleAsync(TestContext.Current.CancellationToken)).JsonDocument.ShouldBe("{\"Setting\":\"draft\"}");
        PublishedConfiguration? restored = await operations.RestoreAsync("payments", "instance", 1, "operator", "rollback", TestContext.Current.CancellationToken);
        restored.ShouldNotBeNull();
        restored.Revision.ShouldBe(3);
        restored.JsonDocument.ShouldBe("{\"Setting\":\"first\"}");
        (await database.Revisions.CountAsync(TestContext.Current.CancellationToken)).ShouldBe(3);
    }

    [Fact]
    public void OperatorPasswordHasher_UsesSaltedHashAndChecksCredentials()
    {
        (string salt, string hash) = OperatorPasswordHasher.Create("correct horse battery staple");

        salt.ShouldNotBe(hash);
        OperatorPasswordHasher.Verify("correct horse battery staple", salt, hash).ShouldBeTrue();
        OperatorPasswordHasher.Verify("wrong password", salt, hash).ShouldBeFalse();
    }

    [Fact]
    public async Task AdminApi_RequiresLocalOperatorLogin()
    {
        string databaseName = Guid.NewGuid().ToString();
        (string salt, string hash) = OperatorPasswordHasher.Create("correct horse battery staple");
        DbContextOptions<ConfigurationServiceDbContext> databaseOptions = new DbContextOptionsBuilder<ConfigurationServiceDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;
        await using (ConfigurationServiceDbContext database = new(databaseOptions))
        {
            database.OperatorAccounts.Add(new OperatorAccount { Username = "admin", PasswordSalt = salt, PasswordHash = hash });
            await database.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.UseTestServer();
        builder.Services.AddDbContext<ConfigurationServiceDbContext>(options => options.UseInMemoryDatabase(databaseName));
        builder.Services.AddScoped<ConfigurationOperations>();
        builder.Services.AddApiDefaults();
        builder.Services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(
            new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        builder.Services.AddAuthentication(Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options => options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            });
        builder.Services.AddAuthorization();
        WebApplication app = builder.Build();
        await using (app)
        {
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapConfigurationApi();
            await app.StartAsync(TestContext.Current.CancellationToken);
            using HttpClient client = app.GetTestClient();
            client.BaseAddress = new Uri("https://localhost");

            using HttpResponseMessage anonymous = await client.GetAsync("/api/v1/admin/services", TestContext.Current.CancellationToken);
            anonymous.StatusCode.ShouldBe(System.Net.HttpStatusCode.Unauthorized);

            using HttpResponseMessage login = await client.PostAsJsonAsync("/api/v1/admin/login", new { username = "admin", password = "correct horse battery staple" }, TestContext.Current.CancellationToken);
            login.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
            string? cookie = login.Headers.GetValues("Set-Cookie").SingleOrDefault()?.Split(';')[0];
            cookie.ShouldNotBeNull();
            client.DefaultRequestHeaders.Add("Cookie", cookie);
            using HttpResponseMessage authenticated = await client.PostAsJsonAsync("/api/v1/admin/services", new { serviceId = "payments", displayName = "Payments" }, TestContext.Current.CancellationToken);
            authenticated.StatusCode.ShouldBe(System.Net.HttpStatusCode.Created);
        }
    }
}
