using System.Security.Cryptography;
using System.Text;

namespace TransactionProcessing.ConfigurationService.Hosting;

/// <summary>Creates high-entropy API keys and verifies their one-way hashes.</summary>
public static class ApiKeyHasher
{
    /// <summary>Creates a new 256-bit URL-safe API key.</summary>
    public static string Generate()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Returns the SHA-256 hash of a high-entropy API key.</summary>
    public static string Hash(string apiKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(apiKey)));
    }

    /// <summary>Checks an API key using a constant-time comparison.</summary>
    public static bool Verify(string apiKey, string expectedHash)
    {
        if (string.IsNullOrEmpty(apiKey) || string.IsNullOrEmpty(expectedHash))
        {
            return false;
        }

        try
        {
            byte[] actual = Convert.FromHexString(Hash(apiKey));
            byte[] expected = Convert.FromHexString(expectedHash);
            return actual.Length == expected.Length && CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
