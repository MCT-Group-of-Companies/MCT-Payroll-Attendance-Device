using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Services.Employees;

public sealed record EmployeeDto(
    long EmployeeId,
    long? CompanyId,
    string CompanyName,
    string EmployeeCode,
    string EmployeeName,
    string? Email,
    string Status,
    string SalaryType,
    decimal BasicSalary,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    decimal ActiveAllowances = 0m);

public sealed record EmployeeAttendanceRowDto(
    DateOnly AttendanceDate,
    string AttendanceStatus,
    decimal DaysWorked,
    decimal OvertimeHours,
    decimal UndertimeHours,
    int LateMinutes);

public sealed record EmployeeDeductionSummaryDto(
    string ItemName,
    decimal InstallmentAmount,
    decimal Balance,
    string Status);

public sealed record EmployeePayrollHistoryDto(
    long PayrollDetailId,
    string PeriodName,
    DateOnly StartDate,
    DateOnly EndDate,
    DateOnly PayDate,
    string PayrollStatus,
    decimal BasicSalary,
    decimal TotalAllowances,
    decimal TotalOvertime,
    decimal GrossSalary,
    decimal TotalDeductions,
    decimal NetSalary);

public sealed record EmployeeProfileDto(
    EmployeeDto Employee,
    IReadOnlyList<EmployeeAttendanceRowDto> AttendanceRecords,
    IReadOnlyList<EmployeeDeductionSummaryDto> ActiveDeductions,
    IReadOnlyList<EmployeePayrollHistoryDto> PayrollHistory,
    decimal SssContribution,
    decimal PhilHealthContribution,
    decimal PagIbigContribution,
    decimal EstimatedTax);

public sealed record CreateEmployeeRequest(
    long? CompanyId,
    string EmployeeCode,
    string EmployeeName,
    string? Email,
    string SalaryType,
    decimal BasicSalary,
    string Status = "ACTIVE",
    string? RequestedRole = null,
    string? RequestedPassword = null);

public sealed record UpdateEmployeeRequest(
    long? ActiveCompanyId,
    string EmployeeCode,
    string EmployeeName,
    string? Email,
    string SalaryType,
    decimal BasicSalary,
    string Status,
    long? TargetCompanyId = null,
    string? RequestedRole = null,
    string? RequestedPassword = null);

public interface IEmployeeService
{
    Task<ServiceResult<IReadOnlyList<EmployeeDto>>> ListAsync(
        string? sessionToken,
        long? companyIdFilter = null,
        bool isActiveCompanyContext = false,
        CancellationToken ct = default);

    Task<ServiceResult<EmployeeProfileDto>> GetProfileAsync(
        string? sessionToken,
        long employeeId,
        long? activeCompanyId = null,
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
    private readonly ISupabaseAuthClient? _supabaseAuthClient;
    private readonly Func<string?> _accessTokenProvider;

    public EmployeeService(
        IAuthorizationService authorizationService,
        Func<PayrollDbContext>? contextFactory = null,
        IAuditLogRepository? auditLogRepository = null,
        TimeProvider? timeProvider = null,
        ISupabaseAuthClient? supabaseAuthClient = null,
        Func<string?>? accessTokenProvider = null)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _contextFactory = contextFactory ?? DbContextFactory.Create;
        _auditLogRepository = auditLogRepository ?? new AuditLogRepository(_contextFactory);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _supabaseAuthClient = supabaseAuthClient;
        _accessTokenProvider = accessTokenProvider ?? (() => AppSession.SupabaseAccessToken);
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
            .Include(e => e.Salary);

        if (auth.Actor.IsSupervisor)
        {
            long scopedCompanyId = companyIdFilter!.Value;
            query = query.Where(e =>
                e.CompanyId == scopedCompanyId
                || e.EmployeeCompanies.Any(ec => ec.CompanyId == scopedCompanyId));
        }
        else if (companyIdFilter.HasValue)
        {
            long targetCompanyId = companyIdFilter.Value;
            query = query.Where(e =>
                e.CompanyId == targetCompanyId
                || e.EmployeeCompanies.Any(ec => ec.CompanyId == targetCompanyId));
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
                e.Salary != null ? e.Salary.SalaryType : "MONTHLY",
                e.Salary != null ? e.Salary.BasicSalary : 0m,
                e.CreatedAt,
                e.UpdatedAt,
                e.Allowances
                    .Where(a => a.Status == "ACTIVE")
                    .Sum(a => a.Amount)))
            .ToListAsync(ct);

        return ServiceResult<IReadOnlyList<EmployeeDto>>.Ok(list, auth);
    }

    public async Task<ServiceResult<EmployeeProfileDto>> GetProfileAsync(
        string? sessionToken,
        long employeeId,
        long? activeCompanyId = null,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageEmployees,
            targetCompanyId: activeCompanyId,
            isActiveCompanyContext: activeCompanyId.HasValue,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<EmployeeProfileDto>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        var employeeEntity = await db.Employees
            .AsNoTracking()
            .Include(e => e.Company)
            .Include(e => e.Salary)
            .Include(e => e.Allowances.Where(a => a.Status == "ACTIVE"))
            .Include(e => e.EmployeeCompanies)
            .FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);

        if (employeeEntity is null)
        {
            return ServiceResult<EmployeeProfileDto>.Fail(ServiceErrorCode.NotFound, "Employee record not found.");
        }

        if (auth.Actor.IsSupervisor
            && employeeEntity.CompanyId != activeCompanyId
            && !employeeEntity.EmployeeCompanies.Any(ec => ec.CompanyId == activeCompanyId))
        {
            return ServiceResult<EmployeeProfileDto>.Fail(
                ServiceErrorCode.Forbidden,
                "You do not have permission to view an employee outside your active company.");
        }

        var dto = new EmployeeDto(
            employeeEntity.EmployeeId,
            employeeEntity.CompanyId,
            employeeEntity.Company?.CompanyName ?? "Unassigned",
            employeeEntity.EmployeeCode,
            employeeEntity.EmployeeName,
            employeeEntity.EmployeeEmail,
            employeeEntity.Status,
            employeeEntity.Salary?.SalaryType ?? "MONTHLY",
            employeeEntity.Salary?.BasicSalary ?? 0m,
            employeeEntity.CreatedAt,
            employeeEntity.UpdatedAt,
            employeeEntity.Allowances.Sum(a => a.Amount));

        var attendance = await db.AttendanceRecords
            .AsNoTracking()
            .Where(a => a.EmployeeId == employeeId)
            .OrderByDescending(a => a.AttendanceDate)
            .Take(60)
            .Select(a => new EmployeeAttendanceRowDto(
                a.AttendanceDate,
                a.AttendanceStatus,
                a.DaysWorked,
                a.OvertimeHours,
                a.UndertimeHours,
                a.LateMinutes))
            .ToListAsync(ct);

        var deductions = await db.EmployeeDeductions
            .AsNoTracking()
            .Include(d => d.ItemType)
            .Where(d => d.EmployeeId == employeeId && d.Status == "ACTIVE" && d.Balance > 0)
            .OrderBy(d => d.ItemType.ItemName)
            .Select(d => new EmployeeDeductionSummaryDto(
                d.ItemType.ItemName,
                d.InstallmentAmount,
                d.Balance,
                d.Status))
            .ToListAsync(ct);

        var payrollHistory = await db.PayrollDetails
            .AsNoTracking()
            .Include(pd => pd.Payroll)
                .ThenInclude(p => p.PayrollPeriod)
            .Where(pd => pd.EmployeeId == employeeId)
            .OrderByDescending(pd => pd.Payroll.PayrollPeriod.StartDate)
            .Take(24)
            .Select(pd => new EmployeePayrollHistoryDto(
                pd.PayrollDetailId,
                pd.Payroll.PayrollPeriod.PeriodName,
                pd.Payroll.PayrollPeriod.StartDate,
                pd.Payroll.PayrollPeriod.EndDate,
                pd.Payroll.PayrollPeriod.PayDate,
                pd.Payroll.Status,
                pd.BasicSalary,
                pd.TotalAllowances,
                pd.TotalOvertime,
                pd.GrossSalary,
                pd.TotalDeductions,
                pd.NetSalary))
            .ToListAsync(ct);

        DateOnly today = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        var activeRates = await db.ContributionRates
            .AsNoTracking()
            .Where(r => r.EffectiveFrom <= today && (r.EffectiveTo == null || r.EffectiveTo >= today))
            .ToListAsync(ct);

        decimal sss = ComputeContribution(activeRates, "SSS", dto.BasicSalary);
        decimal philHealth = ComputeContribution(activeRates, "PHILHEALTH", dto.BasicSalary);
        decimal pagIbig = ComputeContribution(activeRates, "PAGIBIG", dto.BasicSalary);

        decimal grossMonthly = dto.BasicSalary + dto.ActiveAllowances;
        decimal taxable = Math.Max(0m, grossMonthly - sss - philHealth - pagIbig);
        var taxBrackets = (await db.TaxBrackets
            .AsNoTracking()
            .Where(t => t.PayBasis == "MONTHLY" && t.EffectiveFrom <= today && (t.EffectiveTo == null || t.EffectiveTo >= today))
            .ToListAsync(ct))
            .OrderBy(t => t.BracketFrom)
            .ToList();

        decimal estimatedTax = ComputeTax(taxBrackets, taxable);

        return ServiceResult<EmployeeProfileDto>.Ok(
            new EmployeeProfileDto(dto, attendance, deductions, payrollHistory, sss, philHealth, pagIbig, estimatedTax),
            auth);
    }

    public async Task<ServiceResult<EmployeeDto>> CreateAsync(
        string? sessionToken,
        CreateEmployeeRequest request,
        CancellationToken ct = default)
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
        string salaryType = NormalizeSalaryType(request.SalaryType);
        string status = NormalizeEmployeeStatus(request.Status);

        if (string.IsNullOrWhiteSpace(code) || code.Length > 50)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "Employee code is required (max 50 characters).");
        }

        if (string.IsNullOrWhiteSpace(name) || name.Length > 100)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "Employee name is required (max 100 characters).");
        }

        if (request.BasicSalary < 0)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "Basic salary cannot be negative.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();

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

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var employee = new EmployeeEntity
        {
            CompanyId = company.CompanyId,
            EmployeeCode = code,
            EmployeeName = name,
            EmployeeEmail = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(),
            Status = status,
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
            SalaryType = salaryType,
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
                salary_type = salaryType,
                basic_salary = request.BasicSalary
            }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<EmployeeDto>.Ok(await LoadDtoAsync(db, employee.EmployeeId, ct), auth);
    }

    public async Task<ServiceResult<EmployeeDto>> UpdateAsync(
        string? sessionToken,
        long employeeId,
        UpdateEmployeeRequest request,
        CancellationToken ct = default)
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

        EmployeeEntity? employee = await db.Employees
            .Include(e => e.Salary)
            .Include(e => e.EmployeeCompanies)
            .FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);

        if (employee is null)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.NotFound, "Employee was not found.");
        }

        if (TryValidateTargetRoleAccess(auth.Actor, employee, "edit", out string? roleDenialMessage, out string? roleAuditReason))
        {
            await WriteEscalationAuditAsync(auth.Actor, employee.CompanyId, employeeId, roleAuditReason!, ct);
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.Forbidden, roleDenialMessage!);
        }

        bool isSupervisor = string.Equals(employee.Role, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase);

        if (auth.Actor.IsSupervisor)
        {
            if (employee.CompanyId != request.ActiveCompanyId)
            {
                await WriteEscalationAuditAsync(auth.Actor, employee.CompanyId, employeeId, "supervisor_cross_company_employee_edit", ct);
                return ServiceResult<EmployeeDto>.Fail(
                    ServiceErrorCode.Forbidden,
                    "You can only edit employees in your active assigned company.");
            }

            if (request.TargetCompanyId.HasValue && request.TargetCompanyId.Value != employee.CompanyId)
            {
                await WriteEscalationAuditAsync(auth.Actor, request.TargetCompanyId, employeeId, "supervisor_employee_transfer_denied", ct);
                return ServiceResult<EmployeeDto>.Fail(
                    ServiceErrorCode.Forbidden,
                    "Supervisors cannot transfer employees to another company.");
            }
        }

        string code = (request.EmployeeCode ?? string.Empty).Trim().ToUpperInvariant();
        string name = (request.EmployeeName ?? string.Empty).Trim();
        string? normalizedEmail = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim().ToLowerInvariant();
        string salaryType = NormalizeSalaryType(request.SalaryType);
        string status = NormalizeEmployeeStatus(request.Status);

        if (string.IsNullOrWhiteSpace(code) || code.Length > 50 || string.IsNullOrWhiteSpace(name) || name.Length > 100 || request.BasicSalary < 0)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "Invalid employee details.");
        }

        if (isSupervisor && (string.IsNullOrWhiteSpace(normalizedEmail) || !normalizedEmail.Contains('@')))
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "A valid email address is required for Supervisor accounts.");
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

        string oldSnapshot = JsonSerializer.Serialize(new
        {
            company_id = employee.CompanyId,
            employee_code = employee.EmployeeCode,
            employee_name = employee.EmployeeName,
            status = employee.Status,
            salary_type = employee.Salary?.SalaryType,
            basic_salary = employee.Salary?.BasicSalary
        });

        bool supervisorIdentityOrStatusChanged = isSupervisor && (
            !string.Equals(employee.EmployeeEmail, normalizedEmail, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(employee.EmployeeName, name, StringComparison.Ordinal)
            || !string.Equals(employee.Status, status, StringComparison.OrdinalIgnoreCase));

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        if (isSupervisor && employee.AuthUserId.HasValue && supervisorIdentityOrStatusChanged && _supabaseAuthClient is not null)
        {
            ServiceResult<bool> authUpdate = await _supabaseAuthClient.UpdateUserAsync(
                _accessTokenProvider() ?? string.Empty,
                employee.AuthUserId.Value,
                normalizedEmail,
                password: null,
                role: null,
                fullName: name,
                isActive: string.Equals(status, "ACTIVE", StringComparison.OrdinalIgnoreCase),
                ct: ct);

            if (!authUpdate.IsSuccess)
            {
                return ServiceResult<EmployeeDto>.Fail(authUpdate.ErrorCode, authUpdate.Message);
            }
        }

        employee.CompanyId = nextCompanyId;
        employee.EmployeeCode = code;
        employee.EmployeeName = name;
        employee.EmployeeEmail = normalizedEmail;
        employee.Status = status;
        employee.UpdatedAt = now;

        if (isSupervisor && nextCompanyId.HasValue && !employee.EmployeeCompanies.Any(ec => ec.CompanyId == nextCompanyId.Value))
        {
            db.EmployeeCompanies.Add(new EmployeeCompanyEntity
            {
                EmployeeId = employee.EmployeeId,
                CompanyId = nextCompanyId.Value,
                CreatedAt = now
            });
        }

        if (isSupervisor && !string.Equals(status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
        {
            await RevokeActiveSessionsAsync(db, employee.EmployeeId, now, ct);
        }

        if (employee.Salary is null)
        {
            db.EmployeeSalaries.Add(new EmployeeSalaryEntity
            {
                EmployeeId = employee.EmployeeId,
                SalaryType = salaryType,
                BasicSalary = request.BasicSalary,
                CreatedAt = now,
                UpdatedAt = now
            });
        }
        else
        {
            employee.Salary.SalaryType = salaryType;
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
                salary_type = salaryType,
                basic_salary = request.BasicSalary
            }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<EmployeeDto>.Ok(await LoadDtoAsync(db, employee.EmployeeId, ct), auth);
    }

    public async Task<ServiceResult<EmployeeDto>> SetActiveAsync(
        string? sessionToken,
        long employeeId,
        bool isActive,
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
            return ServiceResult<EmployeeDto>.FromAuthorizationFailure(auth);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();

        EmployeeEntity? employee = await db.Employees
            .Include(e => e.Company)
            .Include(e => e.EmployeeCompanies)
                .ThenInclude(ec => ec.Company)
            .FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);

        if (employee is null)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.NotFound, "Employee was not found.");
        }

        if (TryValidateTargetRoleAccess(auth.Actor, employee, "toggle", out string? roleDenialMessage, out string? roleAuditReason))
        {
            await WriteEscalationAuditAsync(auth.Actor, employee.CompanyId, employeeId, roleAuditReason!, ct);
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.Forbidden, roleDenialMessage!);
        }

        bool isSupervisor = string.Equals(employee.Role, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase);

        if (auth.Actor.IsSupervisor && employee.CompanyId != activeCompanyId)
        {
            await WriteEscalationAuditAsync(auth.Actor, employee.CompanyId, employeeId, "supervisor_cross_company_employee_toggle", ct);
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.Forbidden, "You can only manage employees in your active assigned company.");
        }

        if (isActive)
        {
            bool hasActivePrimaryCompany = employee.Company is not null && employee.Company.IsActive;
            bool hasActiveAssignedCompany = isSupervisor && employee.EmployeeCompanies.Any(ec => ec.Company is not null && ec.Company.IsActive);

            if (!hasActivePrimaryCompany && !hasActiveAssignedCompany)
            {
                return ServiceResult<EmployeeDto>.Fail(
                    ServiceErrorCode.ValidationError,
                    isSupervisor
                        ? "Assign this supervisor to an active company before reactivating them."
                        : "Assign this employee to an active company before reactivating them.");
            }
        }

        string oldStatus = employee.Status;
        string newStatus = isActive ? "ACTIVE" : "INACTIVE";
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        if (isSupervisor
            && employee.AuthUserId.HasValue
            && !string.Equals(oldStatus, newStatus, StringComparison.OrdinalIgnoreCase)
            && _supabaseAuthClient is not null)
        {
            ServiceResult<bool> authUpdate = await _supabaseAuthClient.UpdateUserAsync(
                _accessTokenProvider() ?? string.Empty,
                employee.AuthUserId.Value,
                email: null,
                password: null,
                role: null,
                fullName: null,
                isActive: isActive,
                ct: ct);

            if (!authUpdate.IsSuccess)
            {
                return ServiceResult<EmployeeDto>.Fail(authUpdate.ErrorCode, authUpdate.Message);
            }
        }

        if (isActive && isSupervisor && (employee.Company is null || !employee.Company.IsActive))
        {
            long? firstActiveCompanyId = employee.EmployeeCompanies
                .Where(ec => ec.Company is not null && ec.Company.IsActive)
                .Select(ec => (long?)ec.CompanyId)
                .FirstOrDefault();

            if (firstActiveCompanyId.HasValue)
            {
                employee.CompanyId = firstActiveCompanyId.Value;
            }
        }

        employee.Status = newStatus;
        employee.UpdatedAt = now;

        if (isSupervisor && !isActive)
        {
            await RevokeActiveSessionsAsync(db, employee.EmployeeId, now, ct);
        }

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

    public async Task<ServiceResult<EmployeeDto>> ReassignCompanyAsync(
        string? sessionToken,
        long employeeId,
        long targetCompanyId,
        bool keepInactive = false,
        CancellationToken ct = default)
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

        EmployeeEntity? employee = await db.Employees
            .Include(e => e.EmployeeCompanies)
            .FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);
        if (employee is null)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.NotFound, "Employee was not found.");
        }

        if (TryValidateTargetRoleAccess(auth.Actor, employee, "reassign", out string? roleDenialMessage, out string? roleAuditReason))
        {
            await WriteEscalationAuditAsync(auth.Actor, employee.CompanyId, employeeId, roleAuditReason!, ct);
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.Forbidden, roleDenialMessage!);
        }

        bool isSupervisor = string.Equals(employee.Role, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase);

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
        bool willReactivate = string.Equals(employee.Status, "INACTIVE", StringComparison.OrdinalIgnoreCase) && !keepInactive;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        if (isSupervisor && willReactivate && employee.AuthUserId.HasValue && _supabaseAuthClient is not null)
        {
            ServiceResult<bool> authUpdate = await _supabaseAuthClient.UpdateUserAsync(
                _accessTokenProvider() ?? string.Empty,
                employee.AuthUserId.Value,
                email: null,
                password: null,
                role: null,
                fullName: null,
                isActive: true,
                ct: ct);

            if (!authUpdate.IsSuccess)
            {
                return ServiceResult<EmployeeDto>.Fail(authUpdate.ErrorCode, authUpdate.Message);
            }
        }

        employee.CompanyId = targetCompanyId;
        if (willReactivate)
        {
            employee.Status = "ACTIVE";
        }
        employee.UpdatedAt = now;

        if (isSupervisor)
        {
            List<EmployeeCompanyEntity> existingLinks = employee.EmployeeCompanies.ToList();
            if (existingLinks.Count > 0)
            {
                db.EmployeeCompanies.RemoveRange(existingLinks);
            }

            db.EmployeeCompanies.Add(new EmployeeCompanyEntity
            {
                EmployeeId = employee.EmployeeId,
                CompanyId = targetCompanyId,
                CreatedAt = now
            });
        }

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = targetCompanyId,
            Module = AuditModuleEmployee,
            Action = "REASSIGN",
            TableName = "employees",
            RecordId = employee.EmployeeId,
            OldValues = JsonSerializer.Serialize(new { company_id = oldCompanyId, status = oldStatus }),
            NewValues = JsonSerializer.Serialize(new { company_id = employee.CompanyId, status = employee.Status }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<EmployeeDto>.Ok(await LoadDtoAsync(db, employee.EmployeeId, ct), auth);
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

        if (TryValidateTargetRoleAccess(auth.Actor, employee, "delete", out string? roleDenialMessage, out string? roleAuditReason))
        {
            await WriteEscalationAuditAsync(auth.Actor, employee.CompanyId, employeeId, roleAuditReason!, ct);
            return ServiceResult<bool>.Fail(ServiceErrorCode.Forbidden, roleDenialMessage!);
        }

        bool isSupervisor = string.Equals(employee.Role, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase);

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
        Guid? authUserId = employee.AuthUserId;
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

        if (isSupervisor && authUserId.HasValue && _supabaseAuthClient is not null)
        {
            ServiceResult<bool> authDelete = await _supabaseAuthClient.DeleteUserAsync(
                _accessTokenProvider() ?? string.Empty,
                authUserId.Value,
                ct);

            if (!authDelete.IsSuccess)
            {
                return ServiceResult<bool>.Fail(authDelete.ErrorCode, authDelete.Message);
            }
        }

        await tx.CommitAsync(ct);

        return ServiceResult<bool>.Ok(true, auth);
    }

    private static bool TryValidateTargetRoleAccess(
        ActorContext actor,
        EmployeeEntity target,
        string operation,
        out string? errorMessage,
        out string? auditReason)
    {
        if (string.Equals(target.Role, AuthRepository.RoleEmployee, StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = null;
            auditReason = null;
            return false;
        }

        if (string.Equals(target.Role, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase))
        {
            if (actor.IsAdmin)
            {
                errorMessage = null;
                auditReason = null;
                return false;
            }

            errorMessage = operation switch
            {
                "edit" => "Supervisors cannot modify Supervisor accounts.",
                "toggle" => "Supervisors cannot toggle Supervisor accounts.",
                "reassign" => "Supervisors cannot reassign Supervisor accounts.",
                "delete" => "Supervisors cannot delete Supervisor accounts.",
                _ => "Supervisors cannot manage Supervisor accounts."
            };
            auditReason = $"attempt_{operation}_supervisor_account_as_supervisor";
            return true;
        }

        errorMessage = operation switch
        {
            "edit" => "System Administrator accounts cannot be modified here.",
            "toggle" => "System Administrator accounts cannot be toggled here.",
            "reassign" => "System Administrator accounts cannot be reassigned here.",
            "delete" => "System Administrator accounts cannot be deleted here.",
            _ => "System Administrator accounts cannot be modified here."
        };
        auditReason = $"attempt_{operation}_admin_account_as_employee";
        return true;
    }

    private static async Task RevokeActiveSessionsAsync(
        PayrollDbContext db,
        long employeeId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var activeSessions = await db.AuthSessions
            .Where(s => s.EmployeeId == employeeId && s.RevokedAt == null)
            .ToListAsync(ct);

        foreach (var session in activeSessions)
        {
            session.RevokedAt = now;
        }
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

    private static string NormalizeSalaryType(string? salaryType) =>
        string.Equals(salaryType?.Trim(), "DAILY", StringComparison.OrdinalIgnoreCase) ? "DAILY" : "MONTHLY";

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
                e.Salary != null ? e.Salary.SalaryType : "MONTHLY",
                e.Salary != null ? e.Salary.BasicSalary : 0m,
                e.CreatedAt,
                e.UpdatedAt,
                e.Allowances
                    .Where(a => a.Status == "ACTIVE")
                    .Sum(a => a.Amount)))
            .SingleAsync(ct);
    }

    private static decimal ComputeContribution(
        IReadOnlyList<ContributionRateEntity> rates,
        string type,
        decimal basicSalary)
    {
        var match = rates.FirstOrDefault(r =>
            string.Equals(r.ContributionType, type, StringComparison.OrdinalIgnoreCase)
            && basicSalary >= r.SalaryFrom
            && (r.SalaryTo is null || basicSalary <= r.SalaryTo.Value));

        if (match is null)
        {
            return 0m;
        }

        return string.Equals(match.RateType, "PERCENTAGE", StringComparison.OrdinalIgnoreCase)
            ? Math.Round(basicSalary * match.EmployeeShare, 2)
            : Math.Round(match.EmployeeShare, 2);
    }

    private static decimal ComputeTax(IReadOnlyList<TaxBracketEntity> brackets, decimal taxableIncome)
    {
        var bracket = brackets.FirstOrDefault(b =>
            taxableIncome >= b.BracketFrom
            && (b.BracketTo is null || taxableIncome <= b.BracketTo.Value));

        if (bracket is null)
        {
            return 0m;
        }

        decimal excess = Math.Max(0m, taxableIncome - bracket.BracketFrom);
        return Math.Round(bracket.BaseTax + (excess * bracket.Rate), 2);
    }
}
