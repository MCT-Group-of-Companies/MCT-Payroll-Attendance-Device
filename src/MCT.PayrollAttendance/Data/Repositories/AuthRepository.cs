using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data.Entities;

namespace MCT.PayrollAttendance.Data.Repositories;

public sealed record AuthenticatedUser(
    long UserId,
    string Username,
    string FullName,
    string? Email,
    string RoleName,
    IReadOnlyList<string> Permissions);

/// <summary>
/// Repository for user authentication and role-based permission lookup.
/// </summary>
public sealed class AuthRepository
{
    private readonly Func<PayrollDbContext> _contextFactory;

    public AuthRepository(Func<PayrollDbContext>? contextFactory = null)
    {
        _contextFactory = contextFactory ?? DbContextFactory.Create;
    }

    public async Task<AuthenticatedUser?> AuthenticateAsync(
        string emailOrUsername,
        string password,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(emailOrUsername) || string.IsNullOrWhiteSpace(password))
        {
            return null;
        }

        string normalized = emailOrUsername.Trim();

        await using var db = _contextFactory();
        var user = await db.Users
            .Include(u => u.Role)
                .ThenInclude(r => r.RolePermissions)
                    .ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(u =>
                u.IsActive &&
                (u.Username == normalized || u.Email == normalized), ct);

        if (user is null || !user.Role.IsActive || !VerifyPassword(password, user.PasswordHash))
        {
            return null;
        }

        user.LastLoginAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        var permissions = user.Role.RolePermissions
            .Select(rp => rp.Permission.PermissionCode)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new AuthenticatedUser(
            user.UserId,
            user.Username,
            user.FullName,
            user.Email,
            user.Role.RoleName,
            permissions);
    }

    public static string HashPassword(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            iterations: 100_000,
            HashAlgorithmName.SHA256,
            outputLength: 32);

        return $"pbkdf2$100000${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    private static bool VerifyPassword(string password, string storedHash)
    {
        if (storedHash.StartsWith("pbkdf2$", StringComparison.Ordinal))
        {
            var parts = storedHash.Split('$');
            if (parts.Length == 4 &&
                int.TryParse(parts[1], out int iterations))
            {
                byte[] salt = Convert.FromBase64String(parts[2]);
                byte[] expected = Convert.FromBase64String(parts[3]);
                byte[] actual = Rfc2898DeriveBytes.Pbkdf2(
                    password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
                return CryptographicOperations.FixedTimeEquals(actual, expected);
            }
            return false;
        }

        // Fallback for SHA-256 hex-encoded hashes
        byte[] shaBytes = SHA256.HashData(Encoding.UTF8.GetBytes(password));
        string shaHex = Convert.ToHexString(shaBytes);
        return string.Equals(shaHex, storedHash, StringComparison.OrdinalIgnoreCase);
    }
}
