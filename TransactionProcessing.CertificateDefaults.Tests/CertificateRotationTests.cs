using System.Net.Security;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using TransactionProcessing.CertificateDefaults.Internal;
using Xunit;

namespace TransactionProcessing.CertificateDefaults.Tests;

public sealed class CertificateRotationTests
{
    [Fact]
    public async Task Rotation_accepts_a_pfx_with_identical_duplicate_intermediates()
    {
        using var original = new TestCertificates(DateTimeOffset.UtcNow.AddMinutes(20));
        using var replacement = new TestCertificates();
        await using WebApplication app = await Start(original, false, TimeProvider.System, enabled: true);
        var certificates = app.Services.GetRequiredService<KestrelCertificateSet>();

        using X509Certificate2 intermediate = X509CertificateLoader.LoadCertificate(replacement.Intermediate.RawData);
        using X509Certificate2 duplicate = X509CertificateLoader.LoadCertificate(replacement.Intermediate.RawData);
        var chain = new X509Certificate2Collection { replacement.Leaf, intermediate, duplicate };
        byte[] pfx = chain.Export(X509ContentType.Pkcs12, original.Password)!;
        File.WriteAllBytes(original.PfxPath + ".new", pfx);
        File.Move(original.PfxPath + ".new", original.PfxPath, overwrite: true);

        IConfigurationRoot settings = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["TLS:Path"] = original.PfxPath,
                ["TLS:Password"] = original.Password
            }).Build();
        using (CertificateFiles files = CertificateFiles.Read(settings.GetSection("TLS")))
        using (CertificateSnapshot snapshot = CertificateSnapshot.Load(files))
        {
            snapshot.Chain.Count.ShouldBe(1);
            snapshot.ValidateReplacement(DateTimeOffset.UtcNow);
            snapshot.Context.IntermediateCertificates.Count.ShouldBe(1);
        }

        certificates.TryReloadIfDue(DateTimeOffset.UtcNow, NullLogger.Instance);
        certificates.Expires.ShouldBe(new DateTimeOffset(replacement.Leaf.NotAfter.ToUniversalTime()));
        // This test pins the leaf to verify selection independently of OS chain stores.
        // The integration tests separately verify the served chain and trust.
        using var handler = new SocketsHttpHandler { UseProxy = false };
        handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
            certificate?.GetCertHashString() == replacement.Leaf.Thumbprint;
        using var probe = new HttpClient(handler);
        (await probe.GetStringAsync(Address(app), TestContext.Current.CancellationToken)).ShouldBe("ready");
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rotation_waits_for_expiry_window_and_recovers_from_bad_files(bool pem)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using var original = new TestCertificates(now.AddMinutes(30));
        using var replacement = new TestCertificates();
        var clock = new ManualClock(now.AddHours(-2));
        await using WebApplication app = await Start(original, pem, clock, enabled: true);
        await clock.TimerStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        var certificates = app.Services.GetRequiredService<KestrelCertificateSet>();
        string address = Address(app);
        byte[] originalKey = File.ReadAllBytes(original.PrivateKeyPath);

        using var existing = Client(original.Root, out Func<string?> existingThumbprint, out Func<int> handshakes);
        (await existing.GetStringAsync(address, TestContext.Current.CancellationToken)).ShouldBe("ready");
        existingThumbprint().ShouldBe(original.Leaf.Thumbprint);

        if (pem)
        {
            AtomicCopy(replacement.FullChainPath, original.FullChainPath);
            AtomicCopy(replacement.PrivateKeyPath, original.PrivateKeyPath);
        }
        else
        {
            replacement.WritePfx(original.PfxPath + ".new", original.Password);
            File.Move(original.PfxPath + ".new", original.PfxPath, overwrite: true);
        }

        certificates.TryReloadIfDue(clock.GetUtcNow(), NullLogger.Instance);
        certificates.Expires.ShouldBe(new DateTimeOffset(original.Leaf.NotAfter.ToUniversalTime()));
        using (var probe = Client(original.Root, out var thumbprint, out _))
        {
            (await probe.GetStringAsync(address, TestContext.Current.CancellationToken)).ShouldBe("ready");
            thumbprint().ShouldBe(original.Leaf.Thumbprint);
        }

        clock.Set(now);
        if (pem)
        {
            File.WriteAllBytes(original.PrivateKeyPath, originalKey);
        }
        else
        {
            replacement.WritePfx(original.PfxPath, "wrong-password");
        }
        certificates.TryReloadIfDue(clock.GetUtcNow(), NullLogger.Instance);
        using (var probe = Client(original.Root, out var thumbprint, out _))
        {
            (await probe.GetStringAsync(address, TestContext.Current.CancellationToken)).ShouldBe("ready");
            thumbprint().ShouldBe(original.Leaf.Thumbprint);
        }

        string path = pem ? original.FullChainPath : original.PfxPath;
        File.Delete(path);
        certificates.TryReloadIfDue(clock.GetUtcNow(), NullLogger.Instance);
        File.WriteAllText(path, "partial");
        certificates.TryReloadIfDue(clock.GetUtcNow(), NullLogger.Instance);
        using (var probe = Client(original.Root, out var thumbprint, out _))
        {
            (await probe.GetStringAsync(address, TestContext.Current.CancellationToken)).ShouldBe("ready");
            thumbprint().ShouldBe(original.Leaf.Thumbprint);
        }

        if (pem)
        {
            AtomicCopy(replacement.FullChainPath, original.FullChainPath);
            AtomicCopy(replacement.PrivateKeyPath, original.PrivateKeyPath);
        }
        else
        {
            replacement.WritePfx(path, original.Password);
        }

        clock.Set(now.AddMinutes(31));
        certificates.TryReloadIfDue(clock.GetUtcNow(), NullLogger.Instance);
        using (var probe = Client(replacement.Root, out var thumbprint, out _))
        {
            (await probe.GetStringAsync(address, TestContext.Current.CancellationToken)).ShouldBe("ready");
            thumbprint().ShouldBe(replacement.Leaf.Thumbprint);
        }

        (await existing.GetStringAsync(address, TestContext.Current.CancellationToken)).ShouldBe("ready");
        handshakes().ShouldBe(1);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Hosted_service_retries_and_rotates_repeatedly()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using var original = new TestCertificates(now.AddMinutes(20));
        using var second = new TestCertificates(now.AddMinutes(30));
        using var third = new TestCertificates(now.AddMinutes(40));
        await using WebApplication app = await Start(original, false, TimeProvider.System, enabled: true);
        var certificates = app.Services.GetRequiredService<KestrelCertificateSet>();
        using var existing = Client(original.Root, out _, out var handshakes);
        string address = Address(app);
        (await existing.GetStringAsync(address, TestContext.Current.CancellationToken)).ShouldBe("ready");

        foreach (TestCertificates replacement in new[] { second, third })
        {
            replacement.WritePfx(original.PfxPath + ".new", original.Password);
            File.Move(original.PfxPath + ".new", original.PfxPath, overwrite: true);
            DateTimeOffset previous = certificates.Expires;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            while (certificates.Expires == previous)
            {
                await Task.Delay(100, timeout.Token);
            }

            using var probe = Client(replacement.Root, out var thumbprint, out _);
            probe.DefaultRequestVersion = HttpVersion.Version20;
            probe.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;
            using HttpResponseMessage response = await probe.GetAsync(address, TestContext.Current.CancellationToken);
            response.EnsureSuccessStatusCode();
            response.Version.ShouldBe(HttpVersion.Version20);
            thumbprint().ShouldBe(replacement.Leaf.Thumbprint);
            (await existing.GetStringAsync(address, TestContext.Current.CancellationToken)).ShouldBe("ready");
        }

        handshakes().ShouldBe(1);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Expiry_window_boundary_and_disabled_reload()
    {
        using var original = new TestCertificates();
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        await using WebApplication app = await Start(original, false, clock, enabled: false);
        var certificates = app.Services.GetRequiredService<KestrelCertificateSet>();
        DateTimeOffset boundary = certificates.Expires - TimeSpan.FromHours(1);
        certificates.IsDue(boundary.AddTicks(-1)).ShouldBeFalse();
        certificates.IsDue(boundary).ShouldBeTrue();
        certificates.IsDue(certificates.Expires.AddHours(1)).ShouldBeTrue();
        using var replacement = new TestCertificates();
        DateTimeOffset expiry = certificates.Expires;
        replacement.WritePfx(original.PfxPath, original.Password);
        certificates.TryReloadIfDue(expiry, NullLogger.Instance);
        certificates.Expires.ShouldBe(expiry);
        using var probe = Client(original.Root, out var thumbprint, out _);
        (await probe.GetStringAsync(Address(app), TestContext.Current.CancellationToken)).ShouldBe("ready");
        thumbprint().ShouldBe(original.Leaf.Thumbprint);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<WebApplication> Start(TestCertificates files, bool pem, TimeProvider clock, bool enabled)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ServiceOptions:KestrelOptions:Path"] = pem ? files.FullChainPath : files.PfxPath,
            ["ServiceOptions:KestrelOptions:KeyPath"] = pem ? files.PrivateKeyPath : null,
            ["ServiceOptions:KestrelOptions:Password"] = pem ? null : files.Password,
            ["ServiceOptions:KestrelOptions:ReloadEnabled"] = enabled.ToString()
        });
        builder.Services.AddSingleton(clock);
        builder.WebHost.ConfigureTransactionProcessingHttps();
        WebApplication app = builder.Build();
        app.Urls.Add("https://127.0.0.1:0");
        app.MapGet("/", () => "ready");
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private static string Address(WebApplication app) =>
        app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

    private static HttpClient Client(X509Certificate2 root, out Func<string?> thumbprint, out Func<int> handshakes)
    {
        string? captured = null;
        int count = 0;
        var handler = new SocketsHttpHandler { UseProxy = false, MaxConnectionsPerServer = 1 };
        var policy = new X509ChainPolicy
        {
            TrustMode = X509ChainTrustMode.CustomRootTrust,
            RevocationMode = X509RevocationMode.NoCheck,
            DisableCertificateDownloads = true
        };
        policy.CustomTrustStore.Add(root);
        handler.SslOptions.CertificateChainPolicy = policy;
        handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
        {
            captured = certificate?.GetCertHashString();
            Interlocked.Increment(ref count);
            return errors == SslPolicyErrors.None;
        };
        thumbprint = () => captured;
        handshakes = () => count;
        return new HttpClient(handler);
    }

    private static void AtomicCopy(string source, string destination)
    {
        string temporary = destination + ".new";
        File.Copy(source, temporary, overwrite: true);
        File.Move(temporary, destination, overwrite: true);
    }

    private sealed class ManualClock(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset now = initial;
        public TaskCompletionSource TimerStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override DateTimeOffset GetUtcNow() => now;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            TimerStarted.TrySetResult();
            return timer;
        }
        public void Set(DateTimeOffset value) => now = value;
    }
}
