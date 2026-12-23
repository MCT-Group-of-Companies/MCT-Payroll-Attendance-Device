using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Services.Employees;

/// <summary>BasicSalary is the daily rate. Recalculated is only set by a save that changed the shift.</summary>
public sealed record EmployeeDto(
    long EmployeeId,
    long? CompanyId,
    string CompanyName,
    string EmployeeCode,
    string EmployeeName,
    string? Email,
    string Status,
    decimal BasicSalary,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    short RestDays = 65,
    long? ShiftId = null,
    string? ShiftName = null,
    RecalculationResult? Recalculated = null);

/// <summary>A null shift means the company's default.</summary>
public sealed record CreateEmployeeRequest(
    long? CompanyId,
    string EmployeeCode,
    string EmployeeName,
    string? Email,
    decimal BasicSalary,
    string Status = "ACTIVE",
    string? RequestedRole = null,
    string? RequestedPassword = null,
    short RestDays = 65,
    long? ShiftId = null);

/// <summary>A null shift keeps the current one, or uses the default of the company the employee moves to.</summary>
public sealed record UpdateEmployeeRequest(
    long? ActiveCompanyId,
    string EmployeeCode,
    string EmployeeName,
    string? Email,
    decimal BasicSalary,
    string Status,
    long? TargetCompanyId = null,
    string? RequestedRole = null,
    string? RequestedPassword = null,
    short? RestDays = null,
    long? ShiftId = null);

public interface IEmployeeService
{
    Task<ServiceResult<IReadOnlyList<EmployeeDto>>> ListAsync(
        string? sessionToken,
        long? companyIdFilter = null,
        bool isActiveCompanyContext = false,
        CancellationToken ct = default);

    Task<ServiceResult<EmployeeDto>> CreateAsync(
        string? sessionToken,
        CreateEmployeeRequest request,
        CancellationToken ct = default);

    Task<ServiceResult<EmployeeDto>> UpdateAsync(
        string? sessionToken,
        long employeeId,
        UpdateEmployeeRequest request,
        CancellationToken ct = default);

    Task<ServiceResult<EmployeeDto>> SetActiveAsync(
        string? sessionToken,
        long employeeId,
        bool isActive,
        long? activeCompanyId = null,
        CancellationToken ct = default);

    Task<ServiceResult<EmployeeDto>> ReassignCompanyAsync(
        string? sessionToken,
        long employeeId,
        long targetCompanyId,
        bool keepInactive = false,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> DeleteAsync(
        string? sessionToken,
        long employeeId,
        long? activeCompanyId = null,
        CancellationToken ct = default);
}

public sealed class EmployeeService : IEmployeeService
{
    public const string AuditModuleEmployee = "EMPLOYEE";

    private readonly IAuthorizationService _authorizationService;
    private readonly Func<PayrollDbContext> _contextFactory;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly TimeProvider _timeProvider;

    public EmployeeService(
        IAuthorizationService authorizationService,
        Func<PayrollDbContext>? contextFactory = null,
        IAuditLogRepository? auditLogRepository = null,
        TimeProvider? timeProvider = null)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _contextFactory = contextFactory ?? DbContextFactory.Create;
        _auditLogRepository = auditLogRepository ?? new AuditLogRepository(_contextFactory);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ServiceResult<IReadOnlyList<EmployeeDto>>> ListAsync(
        string? sessionToken,
        long? companyIdFilter = null,
        bool isActiveCompanyContext = false,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageEmployees,
            targetCompanyId: companyIdFilter,
            isActiveCompanyContext: isActiveCompanyContext,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<IReadOnlyList<EmployeeDto>>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        IQueryable<EmployeeEntity> query = db.Employees
            .AsNoTracking()
            .Include(e => e.Company)
            .Include(e => e.Salary)
            .Where(e => e.Role == AuthRepository.RoleEmployee);

        if (auth.Actor.IsSupervisor)
        {
            long scopedCompanyId = companyIdFilter!.Value;
            query = query.Where(e => e.CompanyId == scopedCompanyId);
        }
        else if (companyIdFilter.HasValue)
        {
            query = query.Where(e => e.CompanyId == companyIdFilter.Value);
        }

        var list = await query
            .OrderBy(e => e.EmployeeName)
            .Select(e => new EmployeeDto(
                e.EmployeeId,
                e.CompanyId,
                e.Company != null ? e.Company.CompanyName : "Unassigned",
                e.EmployeeCode,
                e.EmployeeName,
                e.EmployeeEmail,
                e.Status,
                e.Salary != null ? e.Salary.BasicSalary : 0m,
                e.CreatedAt,
                e.UpdatedAt,
                e.RestDays,
                e.ShiftId,
                e.Shift != null ? e.Shift.ShiftName : null,
                null))
            .ToListAsync(ct);

        return ServiceResult<IReadOnlyList<EmployeeDto>>.Ok(list, auth);
    }

    public Task<ServiceResult<EmployeeDto>> CreateAsync(
        string? sessionToken,
        CreateEmployeeRequest request,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => CreateCoreAsync(sessionToken, request, ct));

    private async Task<ServiceResult<EmployeeDto>> CreateCoreAsync(
        string? sessionToken,
        CreateEmployeeRequest request,
        CancellationToken ct)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageEmployees,
            targetCompanyId: request.CompanyId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<EmployeeDto>.FromAuthorizationFailure(auth);
        }

        // Prevent creating login credentials or non-EMPLOYEE roles through Employee Management.
        if (!string.IsNullOrWhiteSpace(request.RequestedRole)
            && !string.Equals(request.RequestedRole.Trim(), AuthRepository.RoleEmployee, StringComparison.OrdinalIgnoreCase))
        {
            await WriteEscalationAuditAsync(auth.Actor, request.CompanyId, null, "attempt_create_non_employee_role", ct);
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Regular employee management only creates EMPLOYEE records without login roles.");
        }

        if (!string.IsNullOrWhiteSpace(request.RequestedPassword))
        {
            await WriteEscalationAuditAsync(auth.Actor, request.CompanyId, null, "attempt_set_employee_password", ct);
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Regular EMPLOYEE records cannot have login passwords.");
        }

        if (!request.CompanyId.HasValue)
        {
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.ValidationError,
                "An active target company is required to create an employee.");
        }

        string code = (request.EmployeeCode ?? string.Empty).Trim().ToUpperInvariant();
        string name = (request.EmployeeName ?? string.Empty).Trim();
        string status = NormalizeEmployeeStatus(request.Status);

        if (string.IsNullOrWhiteSpace(code) || code.Length > 50)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "Employee code is required (max 50 characters).");
        }

        if (string.IsNullOrWhiteSpace(name) || name.Length > 100)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "Employee name is required (max 100 characters).");
        }

        if (request.RestDays is < 0 or > 126)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "Choose at least one working day.");
        }

        if (request.BasicSalary < 0)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "Daily rate cannot be negative.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        CompanyEntity? company = await db.Companies
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.CompanyId == request.CompanyId.Value, ct);

        if (company is null || !company.IsActive)
        {
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.ValidationError,
                "The target company does not exist or is inactive.");
        }

        bool duplicateCode = await db.Employees
            .AsNoTracking()
            .AnyAsync(e => e.EmployeeCode.ToLower() == code.ToLower(), ct);

        if (duplicateCode)
        {
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.Conflict,
                $"Employee code '{code}' already exists.");
        }

        CompanyShifts shifts = await CompanyShifts.LoadAsync(db, company.CompanyId, ct);
        if (request.ShiftId is not null && shifts.Find(request.ShiftId) is null)
        {
            return OtherCompanyShift();
        }
        ShiftEntity shift = shifts.For(request.ShiftId);

        var employee = new EmployeeEntity
        {
            CompanyId = company.CompanyId,
            ShiftId = shift.ShiftId,
            EmployeeCode = code,
            EmployeeName = name,
            EmployeeEmail = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(),
            Status = status,
            RestDays = request.RestDays,
            Role = AuthRepository.RoleEmployee,
            FailedLoginAttempts = 0,
            CreatedAt = now,
            UpdatedAt = now
        };

        db.Employees.Add(employee);
        await db.SaveChangesAsync(ct);

        db.EmployeeSalaries.Add(new EmployeeSalaryEntity
        {
            EmployeeId = employee.EmployeeId,
            BasicSalary = request.BasicSalary,
            CreatedAt = now,
            UpdatedAt = now
        });

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = employee.CompanyId,
            Module = AuditModuleEmployee,
            Action = "CREATE",
            TableName = "employees",
            RecordId = employee.EmployeeId,
            OldValues = null,
            NewValues = JsonSerializer.Serialize(new
            {
                employee_id = employee.EmployeeId,
                company_id = employee.CompanyId,
                employee_code = employee.EmployeeCode,
                employee_name = employee.EmployeeName,
                status = employee.Status,
                rest_days = employee.RestDays,
                shift = shift.ShiftName,
                basic_salary = request.BasicSalary
            }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<EmployeeDto>.Ok(await LoadDtoAsync(db, employee.EmployeeId, ct), auth);
    }

    public Task<ServiceResult<EmployeeDto>> UpdateAsync(
        string? sessionToken,
        long employeeId,
        UpdateEmployeeRequest request,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => UpdateCoreAsync(sessionToken, employeeId, request, ct));

    private async Task<ServiceResult<EmployeeDto>> UpdateCoreAsync(
        string? sessionToken,
        long employeeId,
        UpdateEmployeeRequest request,
        CancellationToken ct)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageEmployees,
            targetCompanyId: request.ActiveCompanyId,
            targetRecordId: employeeId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<EmployeeDto>.FromAuthorizationFailure(auth);
        }

        if (!string.IsNullOrWhiteSpace(request.RequestedRole)
            && !string.Equals(request.RequestedRole.Trim(), AuthRepository.RoleEmployee, StringComparison.OrdinalIgnoreCase))
        {
            await WriteEscalationAuditAsync(auth.Actor, request.ActiveCompanyId, employeeId, "attempt_promote_employee_role", ct);
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Employee role cannot be changed through Employee Management.");
        }

        if (!string.IsNullOrWhiteSpace(request.RequestedPassword))
        {
            await WriteEscalationAuditAsync(auth.Actor, request.ActiveCompanyId, employeeId, "attempt_set_employee_password", ct);
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Regular EMPLOYEE records cannot have login passwords.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        EmployeeEntity? employee = await db.Employees
            .Include(e => e.Salary)
            .Include(e => e.Shift)
            .FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);

        if (employee is null)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.NotFound, "Employee was not found.");
        }

        if (!string.Equals(employee.Role, AuthRepository.RoleEmployee, StringComparison.OrdinalIgnoreCase))
        {
            await tx.RollbackAsync(ct);
            await WriteEscalationAuditAsync(auth.Actor, employee.CompanyId, employeeId, "attempt_edit_login_account_as_employee", ct);
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.Forbidden,
                "Admin and Supervisor accounts can only be modified through System Admin User Management.");
        }

        if (auth.Actor.IsSupervisor)
        {
            if (employee.CompanyId != request.ActiveCompanyId)
            {
                await tx.RollbackAsync(ct);
                await WriteEscalationAuditAsync(auth.Actor, employee.CompanyId, employeeId, "supervisor_cross_company_employee_edit", ct);
                return ServiceResult<EmployeeDto>.Fail(
                    ServiceErrorCode.Forbidden,
                    "You can only edit employees in your active assigned company.");
            }

            if (request.TargetCompanyId.HasValue && request.TargetCompanyId.Value != employee.CompanyId)
            {
                await tx.RollbackAsync(ct);
                await WriteEscalationAuditAsync(auth.Actor, request.TargetCompanyId, employeeId, "supervisor_employee_transfer_denied", ct);
                return ServiceResult<EmployeeDto>.Fail(
                    ServiceErrorCode.Forbidden,
                    "Supervisors cannot transfer employees to another company.");
            }
        }

        string code = (request.EmployeeCode ?? string.Empty).Trim().ToUpperInvariant();
        string name = (request.EmployeeName ?? string.Empty).Trim();
        string status = NormalizeEmployeeStatus(request.Status);

        if (string.IsNullOrWhiteSpace(code) || code.Length > 50 || string.IsNullOrWhiteSpace(name) || name.Length > 100 || request.BasicSalary < 0)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "Invalid employee details.");
        }

        if (request.RestDays is < 0 or > 126)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "Choose at least one working day.");
        }

        bool duplicateCode = await db.Employees
            .AsNoTracking()
            .AnyAsync(e => e.EmployeeId != employeeId && e.EmployeeCode.ToLower() == code.ToLower(), ct);

        if (duplicateCode)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.Conflict, $"Employee code '{code}' already exists.");
        }

        long? nextCompanyId = employee.CompanyId;
        if (auth.Actor.IsAdmin && request.TargetCompanyId.HasValue && request.TargetCompanyId.Value != employee.CompanyId)
        {
            bool targetActive = await db.Companies
                .AsNoTracking()
                .AnyAsync(c => c.CompanyId == request.TargetCompanyId.Value && c.IsActive, ct);

            if (!targetActive)
            {
                return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "Target company does not exist or is inactive.");
            }

            nextCompanyId = request.TargetCompanyId.Value;
        }

        CompanyShifts? shifts = nextCompanyId is { } shiftCompanyId ? await CompanyShifts.LoadAsync(db, shiftCompanyId, ct) : null;
        if (request.ShiftId is not null && shifts?.Find(request.ShiftId) is null)
        {
            return OtherCompanyShift();
        }

        // Someone moved to another company starts on its default shift, unless one of its shifts was chosen.
        bool moved = nextCompanyId != employee.CompanyId;
        long? oldShiftId = moved || shifts is null ? null : shifts.For(employee.ShiftId).ShiftId;
        ShiftEntity? shift = shifts?.For(request.ShiftId ?? (moved ? null : employee.ShiftId));

        string oldSnapshot = JsonSerializer.Serialize(new
        {
            company_id = employee.CompanyId,
            employee_code = employee.EmployeeCode,
            employee_name = employee.EmployeeName,
            status = employee.Status,
            rest_days = employee.RestDays,
            shift = employee.Shift?.ShiftName,
            basic_salary = employee.Salary?.BasicSalary
        });

        employee.CompanyId = nextCompanyId;
        employee.ShiftId = shift?.ShiftId;
        employee.EmployeeCode = code;
        employee.EmployeeName = name;
        employee.EmployeeEmail = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
        employee.Status = status;
        employee.RestDays = request.RestDays ?? employee.RestDays;
        employee.UpdatedAt = now;

        if (employee.Salary is null)
        {
            db.EmployeeSalaries.Add(new EmployeeSalaryEntity
            {
                EmployeeId = employee.EmployeeId,
                    BasicSalary = request.BasicSalary,
                CreatedAt = now,
                UpdatedAt = now
            });
        }
        else
        {
            employee.Salary.BasicSalary = request.BasicSalary;
            employee.Salary.UpdatedAt = now;
        }

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = employee.CompanyId,
            Module = AuditModuleEmployee,
            Action = "UPDATE",
            TableName = "employees",
            RecordId = employee.EmployeeId,
            OldValues = oldSnapshot,
            NewValues = JsonSerializer.Serialize(new
            {
                company_id = employee.CompanyId,
                employee_code = employee.EmployeeCode,
                employee_name = employee.EmployeeName,
                status = employee.Status,
                rest_days = employee.RestDays,
                shift = shift?.ShiftName,
                basic_salary = request.BasicSalary
            }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        RecalculationResult? recalculated = shift is null || shift.ShiftId == oldShiftId
            ? null
            : await AttendanceRecalculator.RunAsync(db, shift.CompanyId, shift, [employeeId], auth.Actor.EmployeeId, now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<EmployeeDto>.Ok(await LoadDtoAsync(db, employee.EmployeeId, ct) with { Recalculated = recalculated }, auth);
    }

    public Task<ServiceResult<EmployeeDto>> SetActiveAsync(
        string? sessionToken,
        long employeeId,
        bool isActive,
        long? activeCompanyId = null,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => SetActiveCoreAsync(sessionToken, employeeId, isActive, activeCompanyId, ct));

    private async Task<ServiceResult<EmployeeDto>> SetActiveCoreAsync(
        string? sessionToken,
        long employeeId,
        bool isActive,
        long? activeCompanyId,
        CancellationToken ct)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageEmployees,
            targetCompanyId: activeCompanyId,
            targetRecordId: employeeId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<EmployeeDto>.FromAuthorizationFailure(auth);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();

        EmployeeEntity? employee = await db.Employees
            .Include(e => e.Company)
            .FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);

        if (employee is null)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.NotFound, "Employee was not found.");
        }

        if (!string.Equals(employee.Role, AuthRepository.RoleEmployee, StringComparison.OrdinalIgnoreCase))
        {
            await WriteEscalationAuditAsync(auth.Actor, employee.CompanyId, employeeId, "attempt_toggle_login_account_as_employee", ct);
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.Forbidden, "Only regular EMPLOYEE records can be toggled here.");
        }

        if (auth.Actor.IsSupervisor && employee.CompanyId != activeCompanyId)
        {
            await WriteEscalationAuditAsync(auth.Actor, employee.CompanyId, employeeId, "supervisor_cross_company_employee_toggle", ct);
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.Forbidden, "You can only manage employees in your active assigned company.");
        }

        if (isActive && (employee.Company is null || !employee.Company.IsActive))
        {
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Assign this employee to an active company before reactivating them.");
        }

        string oldStatus = employee.Status;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        employee.Status = isActive ? "ACTIVE" : "INACTIVE";
        if (isActive && employee.ShiftId is null)
        {
            employee.ShiftId = (await CompanyShifts.LoadAsync(db, employee.CompanyId!.Value, ct)).Default.ShiftId;
        }
        employee.UpdatedAt = now;

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = employee.CompanyId,
            Module = AuditModuleEmployee,
            Action = isActive ? "REACTIVATE" : "DEACTIVATE",
            TableName = "employees",
            RecordId = employee.EmployeeId,
            OldValues = JsonSerializer.Serialize(new { status = oldStatus }),
            NewValues = JsonSerializer.Serialize(new { status = employee.Status }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<EmployeeDto>.Ok(await LoadDtoAsync(db, employee.EmployeeId, ct), auth);
    }

    public Task<ServiceResult<EmployeeDto>> ReassignCompanyAsync(
        string? sessionToken,
        long employeeId,
        long targetCompanyId,
        bool keepInactive = false,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => ReassignCompanyCoreAsync(sessionToken, employeeId, targetCompanyId, keepInactive, ct));

    private async Task<ServiceResult<EmployeeDto>> ReassignCompanyCoreAsync(
        string? sessionToken,
        long employeeId,
        long targetCompanyId,
        bool keepInactive,
        CancellationToken ct)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ReassignEmployees,
            targetCompanyId: targetCompanyId,
            targetRecordId: employeeId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<EmployeeDto>.FromAuthorizationFailure(auth);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        EmployeeEntity? employee = await db.Employees.Include(e => e.Shift).FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);
        if (employee is null)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.NotFound, "Employee was not found.");
        }

        if (!string.Equals(employee.Role, AuthRepository.RoleEmployee, StringComparison.OrdinalIgnoreCase))
        {
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Only regular EMPLOYEE records can be reassigned here.");
        }

        CompanyEntity? targetCompany = await db.Companies
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.CompanyId == targetCompanyId, ct);

        if (targetCompany is null || !targetCompany.IsActive)
        {
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.ValidationError,
                "The target company does not exist or is inactive.");
        }

        long? oldCompanyId = employee.CompanyId;
        string oldStatus = employee.Status;
        string? oldShift = employee.Shift?.ShiftName;
        CompanyShifts shifts = await CompanyShifts.LoadAsync(db, targetCompanyId, ct);
        ShiftEntity shift = oldCompanyId == targetCompanyId ? shifts.For(employee.ShiftId) : shifts.Default;

        employee.CompanyId = targetCompanyId;
        employee.ShiftId = shift.ShiftId;
        if (string.Equals(employee.Status, "INACTIVE", StringComparison.OrdinalIgnoreCase) && !keepInactive)
        {
            employee.Status = "ACTIVE";
        }
        employee.UpdatedAt = now;

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = targetCompanyId,
            Module = AuditModuleEmployee,
            Action = "REASSIGN",
            TableName = "employees",
            RecordId = employee.EmployeeId,
            OldValues = JsonSerializer.Serialize(new { company_id = oldCompanyId, status = oldStatus, shift = oldShift }),
            NewValues = JsonSerializer.Serialize(new { company_id = employee.CompanyId, status = employee.Status, shift = shift.ShiftName }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);

        // Days recorded during an earlier stay in this company follow the shift worked there now.
        RecalculationResult? recalculated = oldCompanyId == targetCompanyId
            ? null
            : await AttendanceRecalculator.RunAsync(db, targetCompanyId, shift, [employeeId], auth.Actor.EmployeeId, now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<EmployeeDto>.Ok(await LoadDtoAsync(db, employee.EmployeeId, ct) with { Recalculated = recalculated }, auth);
    }

    public async Task<ServiceResult<bool>> DeleteAsync(
        string? sessionToken,
        long employeeId,
        long? activeCompanyId = null,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageEmployees,
            targetCompanyId: activeCompanyId,
            targetRecordId: employeeId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();

        EmployeeEntity? employee = await db.Employees.FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);
        if (employee is null)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.NotFound, "Employee was not found.");
        }

        if (!string.Equals(employee.Role, AuthRepository.RoleEmployee, StringComparison.OrdinalIgnoreCase))
        {
            await WriteEscalationAuditAsync(auth.Actor, employee.CompanyId, employeeId, "attempt_delete_login_account_as_employee", ct);
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.Forbidden,
                "Admin and Supervisor accounts cannot be deleted from Employee Management.");
        }

        if (auth.Actor.IsSupervisor && employee.CompanyId != activeCompanyId)
        {
            await WriteEscalationAuditAsync(auth.Actor, employee.CompanyId, employeeId, "supervisor_cross_company_employee_delete", ct);
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.Forbidden,
                "You can only delete employees in your active assigned company.");
        }

        string oldSnapshot = JsonSerializer.Serialize(new
        {
            employee_id = employee.EmployeeId,
            company_id = employee.CompanyId,
            employee_code = employee.EmployeeCode,
            employee_name = employee.EmployeeName,
            status = employee.Status
        });

        long? companyId = employee.CompanyId;
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlRawAsync("SET LOCAL app.allow_cascade_delete = 'on';", ct);
        }

        db.Employees.Remove(employee);
        await db.SaveChangesAsync(ct);

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = companyId,
            Module = AuditModuleEmployee,
            Action = "DELETE",
            TableName = "employees",
            RecordId = employeeId,
            OldValues = oldSnapshot,
            NewValues = null,
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<bool>.Ok(true, auth);
    }

    private async Task WriteEscalationAuditAsync(
        ActorContext actor,
        long? companyId,
        long? targetRecordId,
        string reason,
        CancellationToken ct)
    {
        await _auditLogRepository.WriteAsync(new AuditLogEntity
        {
            EmployeeId = actor.EmployeeId,
            CompanyId = companyId,
            Module = AuthorizationService.AuditModuleAuthz,
            Action = AuthorizationService.ActionAccessDenied,
            TableName = AuthorizationService.TableAuthorization,
            RecordId = targetRecordId,
            OldValues = null,
            NewValues = JsonSerializer.Serialize(new { role = actor.Role, reason }),
            CreatedAt = _timeProvider.GetUtcNow()
        }, ct);
    }

    private static ServiceResult<EmployeeDto> OtherCompanyShift() =>
        ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "Choose a shift that belongs to the employee's company.");

    private static string NormalizeEmployeeStatus(string? status)
    {
        string normalized = (status ?? "ACTIVE").Trim().ToUpperInvariant();
        return normalized is "ACTIVE" or "INACTIVE" or "RESIGNED" or "TERMINATED" ? normalized : "ACTIVE";
    }

    private static async Task<EmployeeDto> LoadDtoAsync(PayrollDbContext db, long employeeId, CancellationToken ct)
    {
        return await db.Employees
            .AsNoTracking()
            .Include(e => e.Company)
            .Include(e => e.Salary)
            .Where(e => e.EmployeeId == employeeId)
            .Select(e => new EmployeeDto(
                e.EmployeeId,
                e.CompanyId,
                e.Company != null ? e.Company.CompanyName : "Unassigned",
                e.EmployeeCode,
                e.EmployeeName,
                e.EmployeeEmail,
                e.Status,
                e.Salary != null ? e.Salary.BasicSalary : 0m,
                e.CreatedAt,
                e.UpdatedAt,
                e.RestDays,
                e.ShiftId,
                e.Shift != null ? e.Shift.ShiftName : null,
                null))
            .SingleAsync(ct);
    }
}
