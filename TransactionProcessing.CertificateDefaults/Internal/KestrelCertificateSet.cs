using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace TransactionProcessing.CertificateDefaults.Internal;

internal sealed class KestrelCertificateSet : IDisposable
{
    private sealed class Generation(CertificateSnapshot snapshot)
    {
        public CertificateSnapshot Snapshot { get; } = snapshot;
        public int Connections { get; set; }
        public bool Retired { get; set; }
        public bool Disposed { get; set; }
    }

    private readonly object gate = new();
    private IConfigurationSection configuration = null!;
    private Generation initial = null!;
    private Generation current = null!;
    private bool disposed;

    public bool ReloadEnabled { get; private set; }
    public TimeSpan ReloadBeforeExpiry { get; private set; }
    public DateTimeOffset Expires
    {
        get { lock (gate) return current.Snapshot.Expires; }
    }

    public void Load(IConfigurationSection section)
    {
        configuration = section;
        ReloadEnabled = section.GetValue<bool>("ReloadEnabled");
        ReloadBeforeExpiry = section.GetValue<TimeSpan?>("ReloadBeforeExpiry") ?? TimeSpan.FromHours(1);
        if (ReloadEnabled && ReloadBeforeExpiry <= TimeSpan.Zero)
        {
            throw new InvalidOperationException("ReloadBeforeExpiry must be a positive time span.");
        }

        using CertificateFiles files = CertificateFiles.Read(section);
        initial = current = new Generation(CertificateSnapshot.Load(files));
    }

    public void Configure(KestrelServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.ConfigureHttpsDefaults(https =>
        {
            https.ServerCertificate = initial.Snapshot.Leaf;
            https.ServerCertificateChain = initial.Snapshot.Chain;
            if (ReloadEnabled)
            {
                var previous = https.OnAuthenticate;
                https.OnAuthenticate = (connection, ssl) =>
                {
                    previous?.Invoke(connection, ssl);
                    // Leave explicitly configured endpoint certificates and selectors alone.
                    if (!ReferenceEquals(ssl.ServerCertificate, initial.Snapshot.Leaf) ||
                        ssl.ServerCertificateSelectionCallback is not null)
                    {
                        return;
                    }

                    Acquire(connection, ssl);
                };
            }
        });
    }

    internal bool IsDue(DateTimeOffset now) => Expires - now <= ReloadBeforeExpiry;

    internal void TryReloadIfDue(DateTimeOffset now, ILogger logger)
    {
        Generation expected;
        DateTimeOffset expiry;
        string fingerprint;
        lock (gate)
        {
            if (disposed || !ReloadEnabled || current.Snapshot.Expires - now > ReloadBeforeExpiry)
            {
                return;
            }

            expected = current;
            expiry = current.Snapshot.Expires;
            fingerprint = current.Snapshot.Fingerprint;
        }

        CertificateSnapshot? candidate = null;
        try
        {
            using CertificateFiles files = CertificateFiles.Read(configuration);
            if (files.Fingerprint == fingerprint)
            {
                return;
            }

            candidate = CertificateSnapshot.Load(files, validateCompletePem: true);
            candidate.ValidateReplacement(now);
            if (candidate.Expires <= expiry)
            {
                logger.LogWarning("TLS replacement does not extend the active certificate expiry {Expiry}.", expiry);
                return;
            }

            lock (gate)
            {
                if (disposed || !ReferenceEquals(current, expected)) return;
                Generation retired = current;
                current = new Generation(candidate);
                candidate = null;
                retired.Retired = true;
                ReleaseIfUnused(retired);
                logger.LogInformation("TLS certificate rotated successfully. Thumbprint {Thumbprint}, expiry {Expiry}.",
                    current.Snapshot.Leaf.Thumbprint, current.Snapshot.Expires);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            System.Security.Cryptography.CryptographicException or InvalidOperationException or ArgumentException or FormatException or TimeoutException)
        {
            // Exception messages may include input supplied by a secret provider.
            logger.LogWarning("TLS certificate reload failed ({FailureType}); retaining the active certificate until a valid replacement is available.",
                exception.GetType().Name);
        }
        finally
        {
            candidate?.Dispose();
        }
    }

    private void Acquire(ConnectionContext connection, System.Net.Security.SslServerAuthenticationOptions ssl)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            IConnectionCompleteFeature completion = connection.Features.Get<IConnectionCompleteFeature>()
                ?? throw new InvalidOperationException("Kestrel connection completion is required for TLS rotation.");
            Generation selected = current;
            selected.Connections++;
            try
            {
                ssl.ServerCertificate = null;
                ssl.ServerCertificateContext = selected.Snapshot.Context;
                completion.OnCompleted(_ =>
                {
                    lock (gate)
                    {
                        selected.Connections--;
                        ReleaseIfUnused(selected);
                    }

                    return Task.CompletedTask;
                }, selected);
            }
            catch
            {
                selected.Connections--;
                throw;
            }
        }
    }

    private void ReleaseIfUnused(Generation generation)
    {
        // Kestrel retains the initial context for the lifetime of its HTTPS middleware.
        if (generation.Retired && generation.Connections == 0 && !generation.Disposed &&
            (disposed || !ReferenceEquals(generation, initial)))
        {
            generation.Snapshot.Dispose();
            generation.Disposed = true;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            current.Retired = true;
            initial.Retired = true;
            ReleaseIfUnused(current);
            ReleaseIfUnused(initial);
        }
    }
}
