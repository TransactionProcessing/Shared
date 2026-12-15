using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;

namespace TransactionProcessing.CertificateDefaults.Internal;

internal sealed class CertificateFiles : IDisposable
{
    private CertificateFiles(byte[] contents, byte[]? key, string? password)
    {
        Contents = contents;
        Key = key;
        Password = password;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(BitConverter.GetBytes(contents.Length));
        hash.AppendData(contents);
        if (key is not null)
        {
            hash.AppendData(key);
        }

        Fingerprint = Convert.ToHexString(hash.GetHashAndReset());
    }

    public byte[] Contents { get; }
    public byte[]? Key { get; }
    public string? Password { get; }
    public string Fingerprint { get; }

    public static CertificateFiles Read(IConfigurationSection configuration)
    {
        string? path = configuration["Path"];
        string? password = configuration["Password"];
        string? keyPath = configuration["KeyPath"];
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException("HTTPS certificate configuration is required at ServiceOptions:KestrelOptions:Path.");
        }

        bool pem = !string.IsNullOrWhiteSpace(keyPath);
        if (pem && !string.IsNullOrEmpty(password))
        {
            throw new InvalidOperationException("ServiceOptions:KestrelOptions:Password is only valid for PFX certificates; omit it when using KeyPath.");
        }

        if (!pem && string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException("A password is required for PFX certificates at ServiceOptions:KestrelOptions:Password.");
        }

        byte[] contents = File.ReadAllBytes(path);
        try
        {
            byte[]? key = pem ? File.ReadAllBytes(keyPath!) : null;
            return new CertificateFiles(contents, key, password);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(contents);
            throw;
        }
    }

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(Contents);
        if (Key is not null)
        {
            CryptographicOperations.ZeroMemory(Key);
        }
    }
}
