using System.Globalization;
using System.Security.Cryptography;

namespace MCT.PayrollAttendance.Utils;

/// <summary>
/// Password hashing and verification using PBKDF2-HMAC-SHA256 at 600,000 iterations.
/// </summary>
public static class PasswordHasher
{
    public const int CurrentIterations = 600_000;
    public const int MinIterations = 100_000;
    public const int MaxIterations = 2_000_000;
    public const int SaltSizeBytes = 16;
    public const int HashSizeBytes = 32;

    // Precomputed static 600,000-iteration hash used for dummy verification to reduce timing leaks.
    private static readonly Lazy<string> DummyHash = new(() => HashPassword("MctDummyTimingPassword!#2026"));

    public static string HashPassword(string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            throw new ArgumentException("Password must not be null or empty.", nameof(password));
        }

        return HashPasswordWithIterations(password, CurrentIterations);
    }

    internal static string HashPasswordWithIterations(string password, int iterations)
    {
        if (string.IsNullOrEmpty(password))
        {
            throw new ArgumentException("Password must not be null or empty.", nameof(password));
        }

        if (iterations < MinIterations || iterations > MaxIterations)
        {
            throw new ArgumentOutOfRangeException(nameof(iterations), $"Iterations must be between {MinIterations} and {MaxIterations}.");
        }

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            HashSizeBytes);

        return $"pbkdf2${iterations.ToString(CultureInfo.InvariantCulture)}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool VerifyPassword(string password, string storedHash) =>
        VerifyPassword(password, storedHash, out _);

    public static bool VerifyPassword(string password, string storedHash, out bool needsRehash)
    {
        needsRehash = false;

        if (string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(storedHash))
        {
            return false;
        }

        if (!storedHash.StartsWith("pbkdf2$", StringComparison.Ordinal))
        {
            return false;
        }

        string[] parts = storedHash.Split('$');
        if (parts.Length != 4)
        {
            return false;
        }

        if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int iterations)
            || iterations < MinIterations
            || iterations > MaxIterations)
        {
            return false;
        }

        byte[] salt;
        byte[] expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        if (salt.Length != SaltSizeBytes || expected.Length != HashSizeBytes)
        {
            return false;
        }

        byte[] actual = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            HashSizeBytes);

        bool matched = CryptographicOperations.FixedTimeEquals(actual, expected);
        if (matched && iterations < CurrentIterations)
        {
            needsRehash = true;
        }

        return matched;
    }

    /// <summary>
    /// Runs a real 600,000-iteration PBKDF2 verification against a static dummy hash
    /// so unknown or inactive accounts have comparable response timing.
    /// </summary>
    public static void VerifyDummyPassword(string password)
    {
        _ = VerifyPassword(string.IsNullOrEmpty(password) ? "dummy" : password, DummyHash.Value, out _);
    }
}
