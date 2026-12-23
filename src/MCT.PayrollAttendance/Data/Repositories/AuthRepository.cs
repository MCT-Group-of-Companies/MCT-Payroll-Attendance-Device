using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data.Entities;

namespace MCT.PayrollAttendance.Data.Repositories;

public sealed record AssignedCompanyInfo(long CompanyId, string CompanyName);

public sealed record AuthenticatedUser(
    long EmployeeId,
    string FullName,
    string Email,
    string Role,
    long? HomeCompanyId,
    IReadOnlyList<long> AssignedCompanyIds,
    IReadOnlyList<AssignedCompanyInfo>? AssignedCompanies = null)
{
    public bool IsAdmin => string.Equals(Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase);

    public bool IsSupervisor => string.Equals(Role, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase);
}

public sealed record FailedAttemptUpdateResult(
    int FailedAttempts,
    DateTimeOffset? LockedUntil,
    bool TransitionedToLocked);

public interface IAuthRepository
{
    Task<EmployeeEntity?> FindByEmailAsync(string normalizedEmail, CancellationToken ct = default);

    Task<FailedAttemptUpdateResult> RecordFailedAttemptAsync(
        long employeeId,
        DateTimeOffset now,
        int maxAttempts,
        TimeSpan lockDuration,
        CancellationToken ct = default);

    Task<bool> RecordSuccessfulLoginAsync(
        long employeeId,
        DateTimeOffset now,
        Guid? authUserId = null,
        CancellationToken ct = default);

    Task<bool> CompleteFirstLoginPasswordChangeAsync(
        long employeeId,
        DateTimeOffset now,
        Guid? authUserId = null,
        CancellationToken ct = default);
}

/// <summary>
/// EF Core repository for employee credential lookup and atomic lockout state transitions.
/// </summary>
public sealed class AuthRepository : IAuthRepository
{
    public const string RoleAdmin = "ADMIN";
    public const string RoleSupervisor = "SUPERVISOR";
    public const string RoleEmployee = "EMPLOYEE";

    private readonly Func<PayrollDbContext> _contextFactory;

    public AuthRepository(Func<PayrollDbContext>? contextFactory = null)
    {
        _contextFactory = contextFactory ?? DbContextFactory.Create;
    }

    public async Task<EmployeeEntity?> FindByEmailAsync(string normalizedEmail, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(normalizedEmail))
        {
            return null;
        }

        string emailLower = normalizedEmail.Trim().ToLowerInvariant();

        await using var db = _contextFactory();
        return await db.Employees
            .AsNoTracking()
            .Include(e => e.EmployeeCompanies)
                .ThenInclude(ec => ec.Company)
            .FirstOrDefaultAsync(
                e => (e.Role == RoleAdmin || e.Role == RoleSupervisor)
                     && e.EmployeeEmail != null
                     && e.EmployeeEmail.ToLower() == emailLower,
                ct);
    }

    public async Task<FailedAttemptUpdateResult> RecordFailedAttemptAsync(
        long employeeId,
        DateTimeOffset now,
        int maxAttempts,
        TimeSpan lockDuration,
        CancellationToken ct = default)
    {
        DateTimeOffset lockUntil = now.Add(lockDuration);

        await using var db = _contextFactory();

        if (db.Database.IsNpgsql())
        {
            return await RecordFailedAttemptNpgsqlAsync(db, employeeId, now, maxAttempts, lockUntil, ct);
        }

        // Relational fallback (e.g., SQLite in automated unit tests)
        var employee = await db.Employees.FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);
        if (employee is null)
        {
            return new FailedAttemptUpdateResult(0, null, false);
        }

        if (employee.LockedUntil.HasValue && employee.LockedUntil.Value > now)
        {
            return new FailedAttemptUpdateResult(employee.FailedLoginAttempts, employee.LockedUntil, false);
        }

        int nextAttempts = employee.LockedUntil.HasValue && employee.LockedUntil.Value <= now
            ? 1
            : employee.FailedLoginAttempts + 1;

        bool transitionedToLocked = nextAttempts >= maxAttempts;
        employee.FailedLoginAttempts = nextAttempts;
        employee.LockedUntil = transitionedToLocked ? lockUntil : null;
        employee.UpdatedAt = now;

        await db.SaveChangesAsync(ct);
        return new FailedAttemptUpdateResult(employee.FailedLoginAttempts, employee.LockedUntil, transitionedToLocked);
    }

    private static async Task<FailedAttemptUpdateResult> RecordFailedAttemptNpgsqlAsync(
        PayrollDbContext db,
        long employeeId,
        DateTimeOffset now,
        int maxAttempts,
        DateTimeOffset lockUntil,
        CancellationToken ct)
    {
        DbConnection connection = db.Database.GetDbConnection();
        bool shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(ct);
        }

        try
        {
            // Conditional atomic UPDATE ... RETURNING only when unlocked (or lock has expired).
            await using (DbCommand cmd = connection.CreateCommand())
            {
                cmd.CommandText = """
                    UPDATE employees
                    SET
                        failed_login_attempts = CASE
                            WHEN locked_until IS NOT NULL AND locked_until <= @now THEN 1
                            ELSE failed_login_attempts + 1
                        END,
                        locked_until = CASE
                            WHEN (CASE WHEN locked_until IS NOT NULL AND locked_until <= @now THEN 1 ELSE failed_login_attempts + 1 END) >= @maxAttempts
                                THEN @lockUntil
                            ELSE NULL
                        END,
                        updated_at = @now
                    WHERE employee_id = @employeeId
                      AND (locked_until IS NULL OR locked_until <= @now)
                    RETURNING failed_login_attempts, locked_until;
                    """;

                AddParameter(cmd, "@employeeId", employeeId);
                AddParameter(cmd, "@now", now);
                AddParameter(cmd, "@maxAttempts", maxAttempts);
                AddParameter(cmd, "@lockUntil", lockUntil);

                await using DbDataReader reader = await cmd.ExecuteReaderAsync(ct);
                if (await reader.ReadAsync(ct))
                {
                    int updatedAttempts = reader.GetInt32(0);
                    DateTimeOffset? updatedLockedUntil = reader.IsDBNull(1)
                        ? null
                        : reader.GetFieldValue<DateTimeOffset>(1);
                    bool transitionedToLocked = updatedLockedUntil.HasValue && updatedLockedUntil.Value > now;
                    return new FailedAttemptUpdateResult(updatedAttempts, updatedLockedUntil, transitionedToLocked);
                }
            }

            // 0 rows updated means the account is already locked (or missing); read current state without incrementing.
            await using (DbCommand selectCmd = connection.CreateCommand())
            {
                selectCmd.CommandText = """
                    SELECT failed_login_attempts, locked_until
                    FROM employees
                    WHERE employee_id = @employeeId;
                    """;
                AddParameter(selectCmd, "@employeeId", employeeId);

                await using DbDataReader reader = await selectCmd.ExecuteReaderAsync(ct);
                if (await reader.ReadAsync(ct))
                {
                    int currentAttempts = reader.GetInt32(0);
                    DateTimeOffset? currentLockedUntil = reader.IsDBNull(1)
                        ? null
                        : reader.GetFieldValue<DateTimeOffset>(1);
                    return new FailedAttemptUpdateResult(currentAttempts, currentLockedUntil, false);
                }
            }

            return new FailedAttemptUpdateResult(0, null, false);
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }

    public async Task<bool> RecordSuccessfulLoginAsync(
        long employeeId,
        DateTimeOffset now,
        Guid? authUserId = null,
        CancellationToken ct = default)
    {
        await using var db = _contextFactory();

        if (db.Database.IsNpgsql())
        {
            int affected = await db.Employees
                .Where(e => e.EmployeeId == employeeId
                            && (e.LockedUntil == null || e.LockedUntil <= now))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(e => e.FailedLoginAttempts, 0)
                    .SetProperty(e => e.LockedUntil, (DateTimeOffset?)null)
                    .SetProperty(e => e.LastLoginAt, now)
                    .SetProperty(e => e.UpdatedAt, now)
                    .SetProperty(e => e.AuthUserId, e => e.AuthUserId ?? authUserId),
                    ct);

            return affected > 0;
        }

        // Relational fallback (e.g., SQLite in automated unit tests)
        var employee = await db.Employees.FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);
        if (employee is null || (employee.LockedUntil.HasValue && employee.LockedUntil.Value > now))
        {
            return false;
        }

        employee.FailedLoginAttempts = 0;
        employee.LockedUntil = null;
        employee.LastLoginAt = now;
        employee.UpdatedAt = now;
        if (!employee.AuthUserId.HasValue && authUserId.HasValue)
        {
            employee.AuthUserId = authUserId;
        }

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> CompleteFirstLoginPasswordChangeAsync(
        long employeeId,
        DateTimeOffset now,
        Guid? authUserId = null,
        CancellationToken ct = default)
    {
        await using var db = _contextFactory();

        if (db.Database.IsNpgsql())
        {
            int affected = await db.Employees
                .Where(e => e.EmployeeId == employeeId
                            && (e.LockedUntil == null || e.LockedUntil <= now))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(e => e.MustChangePassword, false)
                    .SetProperty(e => e.TempPasswordExpiresAt, (DateTimeOffset?)null)
                    .SetProperty(e => e.FailedLoginAttempts, 0)
                    .SetProperty(e => e.LockedUntil, (DateTimeOffset?)null)
                    .SetProperty(e => e.LastLoginAt, now)
                    .SetProperty(e => e.UpdatedAt, now)
                    .SetProperty(e => e.AuthUserId, e => e.AuthUserId ?? authUserId),
                    ct);

            return affected > 0;
        }

        var employee = await db.Employees.FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);
        if (employee is null || (employee.LockedUntil.HasValue && employee.LockedUntil.Value > now))
        {
            return false;
        }

        employee.MustChangePassword = false;
        employee.TempPasswordExpiresAt = null;
        employee.FailedLoginAttempts = 0;
        employee.LockedUntil = null;
        employee.LastLoginAt = now;
        employee.UpdatedAt = now;
        if (!employee.AuthUserId.HasValue && authUserId.HasValue)
        {
            employee.AuthUserId = authUserId;
        }

        await db.SaveChangesAsync(ct);
        return true;
    }

    public static bool IsEligibleForLogin(EmployeeEntity employee)
    {
        if (employee is null)
        {
            return false;
        }

        bool isActive = string.Equals(employee.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase);
        bool isAdmin = string.Equals(employee.Role, RoleAdmin, StringComparison.OrdinalIgnoreCase);
        bool isSupervisor = string.Equals(employee.Role, RoleSupervisor, StringComparison.OrdinalIgnoreCase);
        bool hasEmail = !string.IsNullOrWhiteSpace(employee.EmployeeEmail);

        if (!isActive || (!isAdmin && !isSupervisor) || !hasEmail)
        {
            return false;
        }

        if (isSupervisor)
        {
            bool hasActiveAssignedCompany = employee.EmployeeCompanies
                .Any(ec => ec.Company is not null && ec.Company.IsActive);
            return hasActiveAssignedCompany;
        }

        return true;
    }

    private static void AddParameter(DbCommand cmd, string name, object value)
    {
        DbParameter param = cmd.CreateParameter();
        param.ParameterName = name;
        param.Value = value;
        cmd.Parameters.Add(param);
    }
}
