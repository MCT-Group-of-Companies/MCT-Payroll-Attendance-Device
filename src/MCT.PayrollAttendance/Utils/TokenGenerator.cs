using System.Security.Cryptography;
using System.Text;

namespace MCT.PayrollAttendance.Utils;

/// <summary>
/// Generates cryptographically random opaque tokens and computes their SHA-256 hex digests.
/// </summary>
public static class TokenGenerator
{
    public const int TokenSizeBytes = 32;

    public static string GenerateToken()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(TokenSizeBytes);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static string ComputeSha256Hex(string rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            throw new ArgumentException("Token must not be null or whitespace.", nameof(rawToken));
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
