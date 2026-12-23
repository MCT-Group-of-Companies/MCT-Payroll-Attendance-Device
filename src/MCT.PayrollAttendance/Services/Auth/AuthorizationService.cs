using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Utils;

namespace MCT.PayrollAttendance.Services.Auth;

/// <summary>
/// Centralized, fail-closed PostgreSQL-backed authorization service enforcing role separation of duties,
/// live session validity, active status, and Supervisor multi-company scoping.
/// </summary>
public sealed class AuthorizationService : IAuthorizationService
{
    public const string AuditModuleAuthz = "AUTHZ";
    public const string ActionAccessDenied = "ACCESS_DENIED";
    public const string TableAuthorization = "authorization";

    private static readonly HashSet<Permission> AdminPermissions =
    [
        Permission.ManageCompanies,
        Permission.ManageUsers,
        Permission.ViewAuditLogs,
        Permission.ManageEmployees,
        Permission.ReassignEmployees
    ];

    private static readonly HashSet<Permission> SupervisorPermissions =
    [
        Permission.ManageEmployees,
        Permission.ViewDashboard,
        Permission.ManageAttendance,
        Permission.ManageDeductions,
        Permission.ManagePayroll,
        Permission.ManagePayslips,
        Permission.ManageConfiguration
    ];

    private static readonly HashSet<string> AdminModules = new(StringComparer.OrdinalIgnoreCase)
    {
        "Admin",
        "Employees",
        "PayrollConfig"
    };

    private static readonly HashSet<string> SupervisorModules = new(StringComparer.OrdinalIgnoreCase)
    {
        "Dashboard",
        "Employees",
        "Attendance",
        "Deductions",
        "Payroll",
        "Payslips",
        "PayrollConfig"
    };

    private readonly Func<PayrollDbContext> _contextFactory;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly TimeProvider _timeProvider;

    public AuthorizationService(
        Func<PayrollDbContext>? contextFactory = null,
        IAuditLogRepository? auditLogRepository = null,
        TimeProvider? timeProvider = null)
    {
        _contextFactory = contextFactory ?? DbContextFactory.Create;
        _auditLogRepository = auditLogRepository ?? new AuditLogRepository(_contextFactory);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<AuthorizationResult> AuthorizeAsync(
        string? sessionToken,
        Permission permission,
        long? targetCompanyId = null,
        long? targetRecordId = null,
        bool isActiveCompanyContext = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sessionToken))
        {
            return AuthorizationResult.InvalidateSession("Your session has expired. Please sign in again.");
        }

        string tokenHash = TokenGenerator.ComputeSha256Hex(sessionToken);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        await using var db = _contextFactory();

        AuthSessionEntity? session = await db.AuthSessions
            .Include(s => s.Employee)
                .ThenInclude(e => e.EmployeeCompanies)
                    .ThenInclude(ec => ec.Company)
            .FirstOrDefaultAsync(s => s.TokenHash == tokenHash, ct);

        if (session is null || session.RevokedAt.HasValue || session.ExpiresAt <= now)
        {
            return AuthorizationResult.InvalidateSession("Your session is no longer valid. Please sign in again.");
        }

        EmployeeEntity? employee = session.Employee;
        if (employee is null
            || !string.Equals(employee.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase)
            || string.Equals(employee.Role, AuthRepository.RoleEmployee, StringComparison.OrdinalIgnoreCase))
        {
            if (employee is not null)
            {
                await RevokeActiveSessionsAsync(db, employee.EmployeeId, now, ct);
            }
            return AuthorizationResult.InvalidateSession("Your account is no longer active. Please sign in again or contact an administrator.");
        }

        bool isAdmin = string.Equals(employee.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase);
        bool isSupervisor = string.Equals(employee.Role, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase);

        if (!isAdmin && !isSupervisor)
        {
            await RevokeActiveSessionsAsync(db, employee.EmployeeId, now, ct);
            return AuthorizationResult.InvalidateSession("Your account role is not authorized to access this application.");
        }

        List<AssignedCompanyInfo> activeAssignedCompanies = employee.EmployeeCompanies
            .Where(ec => ec.Company is not null && ec.Company.IsActive)
            .Select(ec => new AssignedCompanyInfo(ec.CompanyId, ec.Company!.CompanyName))
            .DistinctBy(c => c.CompanyId)
            .OrderBy(c => c.CompanyName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (isSupervisor && activeAssignedCompanies.Count == 0)
        {
            await RevokeActiveSessionsAsync(db, employee.EmployeeId, now, ct);
            return AuthorizationResult.InvalidateSession(
                "You no longer have any active assigned companies. Please contact an administrator.");
        }

        long? resolvedActiveCompanyId = isSupervisor
            ? (targetCompanyId.HasValue && activeAssignedCompanies.Any(c => c.CompanyId == targetCompanyId.Value)
                ? targetCompanyId.Value
                : activeAssignedCompanies[0].CompanyId)
            : null;

        var actor = new ActorContext(
            employee.EmployeeId,
            employee.EmployeeName,
            employee.EmployeeEmail ?? string.Empty,
            employee.Role,
            employee.Status,
            employee.CompanyId,
            activeAssignedCompanies,
            resolvedActiveCompanyId);

        if (isAdmin)
        {
            if (!AdminPermissions.Contains(permission))
            {
                await WriteAccessDeniedAuditAsync(actor, permission, targetCompanyId, targetRecordId, "role_separation_admin_operational_denied", now, ct);
                return AuthorizationResult.Deny(actor, "System Administrators can only access configuration and employee management modules.");
            }

            return AuthorizationResult.Allow(actor);
        }

        // Supervisor path
        if (!SupervisorPermissions.Contains(permission))
        {
            await WriteAccessDeniedAuditAsync(actor, permission, targetCompanyId, targetRecordId, "role_separation_supervisor_admin_denied", now, ct);
            return AuthorizationResult.Deny(actor, "Supervisors are not permitted to perform System Administrator actions.");
        }

        if (!targetCompanyId.HasValue)
        {
            await WriteAccessDeniedAuditAsync(actor, permission, null, targetRecordId, "missing_target_company_id", now, ct);
            return AuthorizationResult.Deny(actor, "An active assigned company is required for this operation.");
        }

        bool isAssignedAndActive = activeAssignedCompanies.Any(c => c.CompanyId == targetCompanyId.Value);
        if (!isAssignedAndActive)
        {
            bool companyDeletedOrInactive = !await db.Companies
                .AsNoTracking()
                .AnyAsync(c => c.CompanyId == targetCompanyId.Value && c.IsActive, ct);

            if (isActiveCompanyContext || companyDeletedOrInactive)
            {
                return AuthorizationResult.RevokeCompany(
                    actor,
                    "Your previously selected company is no longer available. Switched to your next active company.");
            }

            await WriteAccessDeniedAuditAsync(actor, permission, targetCompanyId, targetRecordId, "cross_company_access_denied", now, ct);
            return AuthorizationResult.Deny(actor, "You are not authorized to access records for another company.");
        }

        return AuthorizationResult.Allow(actor);
    }

    public bool CanAccessModule(string? role, string pageKey)
    {
        if (string.IsNullOrWhiteSpace(role) || string.IsNullOrWhiteSpace(pageKey))
        {
            return false;
        }

        if (string.Equals(role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase))
        {
            return AdminModules.Contains(pageKey.Trim());
        }

        if (string.Equals(role, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase))
        {
            return SupervisorModules.Contains(pageKey.Trim());
        }

        return false;
    }

    public string GetDefaultModule(string? role)
    {
        if (string.Equals(role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase))
        {
            return "Admin";
        }

        return "Dashboard";
    }

    private static async Task RevokeActiveSessionsAsync(
        PayrollDbContext db,
        long employeeId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var openSessions = await db.AuthSessions
            .Where(s => s.EmployeeId == employeeId && s.RevokedAt == null)
            .ToListAsync(ct);

        if (openSessions.Count == 0)
        {
            return;
        }

        foreach (var openSession in openSessions)
        {
            openSession.RevokedAt = now;
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task WriteAccessDeniedAuditAsync(
        ActorContext actor,
        Permission permission,
        long? targetCompanyId,
        long? targetRecordId,
        string reason,
        DateTimeOffset now,
        CancellationToken ct)
    {
        string details = JsonSerializer.Serialize(new
        {
            permission = permission.ToString(),
            role = actor.Role,
            target_company_id = targetCompanyId,
            reason
        });

        // Verify targetCompanyId still exists before putting it on FK column to avoid FK violation on non-existent IDs.
        long? safeCompanyId = null;
        if (targetCompanyId.HasValue)
        {
            await using var db = _contextFactory();
            if (await db.Companies.AsNoTracking().AnyAsync(c => c.CompanyId == targetCompanyId.Value, ct))
            {
                safeCompanyId = targetCompanyId.Value;
            }
        }

        await _auditLogRepository.WriteAsync(new AuditLogEntity
        {
            EmployeeId = actor.EmployeeId,
            CompanyId = safeCompanyId,
            Module = AuditModuleAuthz,
            Action = ActionAccessDenied,
            TableName = TableAuthorization,
            RecordId = targetRecordId,
            OldValues = null,
            NewValues = details,
            CreatedAt = now
        }, ct);
    }
}
