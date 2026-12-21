using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace TransactionProcessing.CertificateDefaults.Internal;

internal sealed class CertificateSnapshot : IDisposable
{
    private readonly X509Certificate2Collection chain;

    public CertificateSnapshot(X509Certificate2 leaf, X509Certificate2Collection chain, string fingerprint)
    {
        Leaf = leaf;
        this.chain = chain;
        Fingerprint = fingerprint;
        Context = SslStreamCertificateContext.Create(leaf, chain, offline: true);
    }

    public X509Certificate2 Leaf { get; }
    public X509Certificate2Collection Chain => chain;
    public SslStreamCertificateContext Context { get; }
    public string Fingerprint { get; }
    public DateTimeOffset Expires => Leaf.NotAfter.ToUniversalTime();

    public static CertificateSnapshot Load(CertificateFiles files, bool validateCompletePem = false)
    {
        byte[] contents = files.Contents;
        byte[]? key = files.Key;
        var imported = new X509Certificate2Collection();
        X509Certificate2? leaf = null;
        try
        {
            if (key is not null)
            {
                string certificateText = Encoding.UTF8.GetString(contents).Replace(
                    "-----END CERTIFICATE----------BEGIN CERTIFICATE-----",
                    "-----END CERTIFICATE-----\n-----BEGIN CERTIFICATE-----",
                    StringComparison.Ordinal);
                if (validateCompletePem && !Regex.IsMatch(certificateText,
                    @"\A\s*(?:-----BEGIN CERTIFICATE-----\s+[A-Za-z0-9+/=\s]+?-----END CERTIFICATE-----\s*)+\z",
                    RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
                {
                    throw new InvalidOperationException("The PEM certificate file is incomplete or malformed.");
                }
                imported.ImportFromPem(certificateText);
                if (imported.Count == 0)
                {
                    throw new InvalidOperationException("The PEM certificate file contains no certificates.");
                }

                leaf = X509Certificate2.CreateFromPem(imported[0].ExportCertificatePem(), Encoding.UTF8.GetString(key));
                if (OperatingSystem.IsWindows())
                {
                    string temporaryPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                    byte[] pfx = leaf.Export(X509ContentType.Pkcs12, temporaryPassword);
                    try
                    {
                        X509Certificate2 persisted = X509CertificateLoader.LoadPkcs12(pfx, temporaryPassword, GetKeyStorageFlags());
                        leaf.Dispose();
                        leaf = persisted;
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(pfx);
                    }
                }

                imported[0].Dispose();
                imported.RemoveAt(0);
            }
            else
            {
                imported = X509CertificateLoader.LoadPkcs12Collection(contents, files.Password, GetKeyStorageFlags());
                X509Certificate2[] leaves = imported.Cast<X509Certificate2>().Where(c => c.HasPrivateKey).ToArray();
                if (leaves.Length != 1)
                {
                    throw new InvalidOperationException("The PFX must contain exactly one certificate with a private key.");
                }

                leaf = leaves[0];
                imported.Remove(leaf);
            }

            // Some PKCS#12 exporters include the issuing CA both automatically and
            // through an explicit CA argument. Collapse identical certificates before
            // ordering the chain, while preserving distinct certificates with the
            // same subject so ambiguous issuer links are still rejected.
            for (int i = imported.Count - 1; i >= 0; i--)
            {
                for (int j = 0; j < i; j++)
                {
                    if (imported[i].RawData.AsSpan().SequenceEqual(imported[j].RawData))
                    {
                        imported[i].Dispose();
                        imported.RemoveAt(i);
                        break;
                    }
                }
            }

            return new CertificateSnapshot(leaf, imported, files.Fingerprint);
        }
        catch
        {
            leaf?.Dispose();
            foreach (X509Certificate2 certificate in imported)
            {
                certificate.Dispose();
            }

            throw;
        }
    }

    public void ValidateReplacement(DateTimeOffset now)
    {
        ValidateLeaf(now);
        List<X509Certificate2> ordered = OrderChain(now);
        VerifyChain(ordered, now);
        if (ordered.Count == 1 && !Leaf.SubjectName.RawData.AsSpan().SequenceEqual(Leaf.IssuerName.RawData))
        {
            VerifySystemTrust(now);
        }
    }

    private void ValidateLeaf(DateTimeOffset now)
    {
        if (!Leaf.HasPrivateKey || now < Leaf.NotBefore.ToUniversalTime() || now >= Expires)
        {
            throw new InvalidOperationException("The replacement certificate is not currently valid or has no private key.");
        }
        foreach (X509EnhancedKeyUsageExtension usage in Leaf.Extensions.OfType<X509EnhancedKeyUsageExtension>())
        {
            if (!usage.EnhancedKeyUsages.Cast<Oid>().Any(oid => oid.Value is "1.3.6.1.5.5.7.3.1" or "2.5.29.37.0"))
            {
                throw new InvalidOperationException("The replacement certificate does not permit server authentication.");
            }
        }
    }

    private List<X509Certificate2> OrderChain(DateTimeOffset now)
    {
        // Validate the supplied issuer links without requiring the deployment's private CA
        // to be installed in the server trust store.
        var remaining = Chain.Cast<X509Certificate2>().ToList();
        var ordered = new List<X509Certificate2> { Leaf };
        X509Certificate2 current = Leaf;
        while (remaining.Count > 0)
        {
            X509Certificate2[] issuers = remaining.Where(c => c.SubjectName.RawData.AsSpan().SequenceEqual(current.IssuerName.RawData)).ToArray();
            if (issuers.Length != 1)
            {
                throw new InvalidOperationException("The replacement chain contains missing or ambiguous issuer links.");
            }

            current = issuers[0];
            if (now < current.NotBefore.ToUniversalTime() || now >= current.NotAfter.ToUniversalTime() ||
                !current.Extensions.OfType<X509BasicConstraintsExtension>().Any(c => c.CertificateAuthority))
            {
                throw new InvalidOperationException("The replacement chain contains an invalid CA certificate.");
            }

            ordered.Add(current);
            remaining.Remove(current);
        }

        return ordered;
    }

    private void VerifyChain(List<X509Certificate2> ordered, DateTimeOffset now)
    {
        using var verification = new X509Chain();
        verification.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        verification.ChainPolicy.CustomTrustStore.Add(ordered[^1]);
        verification.ChainPolicy.ExtraStore.AddRange(Chain);
        verification.ChainPolicy.DisableCertificateDownloads = true;
        verification.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        verification.ChainPolicy.VerificationTime = now.UtcDateTime;
        verification.ChainPolicy.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority;
        bool valid = verification.Build(Leaf);
        X509Certificate2[] built = verification.ChainElements.Cast<X509ChainElement>().Select(e => e.Certificate).ToArray();
        if (!valid || built.Length != ordered.Count ||
            !built.Select(c => c.Thumbprint).SequenceEqual(ordered.Select(c => c.Thumbprint)))
        {
            throw new InvalidOperationException("The replacement certificate chain could not be verified.");
        }
    }

    private void VerifySystemTrust(DateTimeOffset now)
    {
        using var systemChain = new X509Chain();
        systemChain.ChainPolicy.DisableCertificateDownloads = true;
        systemChain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        systemChain.ChainPolicy.VerificationTime = now.UtcDateTime;
        if (!systemChain.Build(Leaf))
        {
            throw new InvalidOperationException("The replacement is missing its intermediate chain.");
        }
    }

    public void Dispose()
    {
        Leaf.Dispose();
        foreach (X509Certificate2 certificate in chain)
        {
            certificate.Dispose();
        }
    }

    private static X509KeyStorageFlags GetKeyStorageFlags() => OperatingSystem.IsWindows()
        ? X509KeyStorageFlags.UserKeySet
        : X509KeyStorageFlags.EphemeralKeySet;
}
