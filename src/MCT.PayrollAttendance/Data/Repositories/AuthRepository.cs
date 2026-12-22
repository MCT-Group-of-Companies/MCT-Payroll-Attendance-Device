using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data.Entities;

namespace MCT.PayrollAttendance.Data.Repositories;

public sealed record AuthenticatedUser(
    long EmployeeId,
    string Username,
    string FullName,
    string? Email,
    string Role,
    long HomeCompanyId,
    IReadOnlyList<long> AssignedCompanyIds)
{
    public bool IsAdmin => string.Equals(Role, "ADMIN", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Repository for employee login authentication (ADMIN and SUPERVISOR roles).
/// </summary>
public sealed class AuthRepository
{
    public const string RoleAdmin = "ADMIN";
    public const string RoleSupervisor = "SUPERVISOR";
    public const string RoleEmployee = "EMPLOYEE";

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

        string normalizedLower = emailOrUsername.Trim().ToLowerInvariant();

        await using var db = _contextFactory();
        var employee = await db.Employees
            .Include(e => e.EmployeeCompanies)
            .FirstOrDefaultAsync(e =>
                e.Status == "ACTIVE" &&
                (e.Role == RoleAdmin || e.Role == RoleSupervisor) &&
                e.Username != null &&
                e.PasswordHash != null &&
                (e.Username.ToLower() == normalizedLower ||
                 (e.EmployeeEmail != null && e.EmployeeEmail.ToLower() == normalizedLower)), ct);

        if (employee is null || !IsEligibleForLogin(employee) || !VerifyPassword(password, employee.PasswordHash!))
        {
            return null;
        }

        employee.LastLoginAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        IReadOnlyList<long> assignedCompanyIds = employee.EmployeeCompanies
            .Select(ec => ec.CompanyId)
            .Distinct()
            .OrderBy(id => id)
            .ToList();

        return new AuthenticatedUser(
            employee.EmployeeId,
            employee.Username!,
            employee.EmployeeName,
            employee.EmployeeEmail,
            employee.Role,
            employee.CompanyId,
            assignedCompanyIds);
    }

    public static bool IsEligibleForLogin(EmployeeEntity employee)
    {
        if (employee is null)
        {
            return false;
        }

        bool isActive = string.Equals(employee.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase);
        bool hasLoginRole = string.Equals(employee.Role, RoleAdmin, StringComparison.OrdinalIgnoreCase)
            || string.Equals(employee.Role, RoleSupervisor, StringComparison.OrdinalIgnoreCase);
        bool hasCredentials = !string.IsNullOrWhiteSpace(employee.Username)
            && !string.IsNullOrWhiteSpace(employee.PasswordHash);

        return isActive && hasLoginRole && hasCredentials;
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

    public static bool VerifyPassword(string password, string storedHash)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(storedHash))
        {
            return false;
        }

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
