using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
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
    decimal ActiveAllowances = 0m,
    DateOnly DateHired = default,
    string Shift = "MORNING",
    string WorkingDays = "0111110",
    bool HasSss = false,
    decimal SssAmount = 0m,
    bool HasPhilHealth = false,
    decimal PhilHealthAmount = 0m,
    bool HasPagIbig = false,
    decimal PagIbigAmount = 0m,
    bool HasCashBond = false,
    decimal CashBondAmount = 0m,
    bool HasOthers = false,
    decimal OthersAmount = 0m,
    string Role = AuthRepository.RoleEmployee);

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
    string? RequestedPassword = null,
    DateOnly? DateHired = null,
    string Shift = "MORNING",
    string WorkingDays = "0111110",
    bool HasSss = false,
    decimal SssAmount = 0m,
    bool HasPhilHealth = false,
    decimal PhilHealthAmount = 0m,
    bool HasPagIbig = false,
    decimal PagIbigAmount = 0m,
    bool HasCashBond = false,
    decimal CashBondAmount = 0m,
    bool HasOthers = false,
    decimal OthersAmount = 0m,
    string Role = AuthRepository.RoleEmployee);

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
    string? RequestedPassword = null,
    DateOnly? DateHired = null,
    string Shift = "MORNING",
    string WorkingDays = "0111110",
    bool HasSss = false,
    decimal SssAmount = 0m,
    bool HasPhilHealth = false,
    decimal PhilHealthAmount = 0m,
    bool HasPagIbig = false,
    decimal PagIbigAmount = 0m,
    bool HasCashBond = false,
    decimal CashBondAmount = 0m,
    bool HasOthers = false,
    decimal OthersAmount = 0m,
    string Role = AuthRepository.RoleEmployee);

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
    private readonly IEmployeeRepository _employeeRepository;
    private readonly TimeProvider _timeProvider;
    private readonly ISupabaseAuthClient? _supabaseAuthClient;
    private readonly Func<string?> _accessTokenProvider;

    public EmployeeService(
        IAuthorizationService authorizationService,
        Func<PayrollDbContext>? contextFactory = null,
        IAuditLogRepository? auditLogRepository = null,
        TimeProvider? timeProvider = null,
        ISupabaseAuthClient? supabaseAuthClient = null,
        Func<string?>? accessTokenProvider = null,
        IEmployeeRepository? employeeRepository = null)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _contextFactory = contextFactory ?? DbContextFactory.Create;
        _auditLogRepository = auditLogRepository ?? new AuditLogRepository(_contextFactory);
        _employeeRepository = employeeRepository ?? new EmployeeRepository(_contextFactory);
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
            .Include(e => e.Salary)
            .Include(e => e.Benefits)
            .AsQueryable();

        if (auth.Actor.IsSupervisor)
        {
            long scopedCompanyId = companyIdFilter!.Value;
            query = query.Where(e =>
                e.Role != AuthRepository.RoleAdmin
                && (e.CompanyId == scopedCompanyId
                    || e.EmployeeCompanies.Any(ec => ec.CompanyId == scopedCompanyId)));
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
                    .Sum(a => a.Amount),
                e.DateHired,
                e.Shift,
                e.WorkingDays,
                e.Benefits != null && e.Benefits.HasSss,
                e.Benefits != null ? e.Benefits.SssAmount : 0m,
                e.Benefits != null && e.Benefits.HasPhilHealth,
                e.Benefits != null ? e.Benefits.PhilHealthAmount : 0m,
                e.Benefits != null && e.Benefits.HasPagIbig,
                e.Benefits != null ? e.Benefits.PagIbigAmount : 0m,
                e.Benefits != null && e.Benefits.HasCashBond,
                e.Benefits != null ? e.Benefits.CashBondAmount : 0m,
                e.Benefits != null && e.Benefits.HasOthers,
                e.Benefits != null ? e.Benefits.OthersAmount : 0m,
                e.Role))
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
            .Include(e => e.Benefits)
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
            employeeEntity.Allowances.Sum(a => a.Amount),
            employeeEntity.DateHired,
            employeeEntity.Shift,
            employeeEntity.WorkingDays,
            employeeEntity.Benefits?.HasSss ?? false,
            employeeEntity.Benefits?.SssAmount ?? 0m,
            employeeEntity.Benefits?.HasPhilHealth ?? false,
            employeeEntity.Benefits?.PhilHealthAmount ?? 0m,
            employeeEntity.Benefits?.HasPagIbig ?? false,
            employeeEntity.Benefits?.PagIbigAmount ?? 0m,
            employeeEntity.Benefits?.HasCashBond ?? false,
            employeeEntity.Benefits?.CashBondAmount ?? 0m,
            employeeEntity.Benefits?.HasOthers ?? false,
            employeeEntity.Benefits?.OthersAmount ?? 0m,
            employeeEntity.Role);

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
        decimal sss = employeeEntity.Benefits is { HasSss: true } bSss ? bSss.SssAmount : 0m;
        decimal philHealth = employeeEntity.Benefits is { HasPhilHealth: true } bPhil ? bPhil.PhilHealthAmount : 0m;
        decimal pagIbig = employeeEntity.Benefits is { HasPagIbig: true } bPag ? bPag.PagIbigAmount : 0m;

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

        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateOnly localToday = DateOnly.FromDateTime(now.LocalDateTime);

        if (!EmployeeValidator.TryValidateCreate(request, localToday, out ValidatedEmployeeInput? validated, out string? validationError)
            || validated is null)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, validationError ?? "Invalid employee details.");
        }

        string code = (request.EmployeeCode ?? string.Empty).Trim().ToUpperInvariant();
        if (code.Length > 50)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "Employee code must be 50 characters or fewer.");
        }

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

        if (string.IsNullOrWhiteSpace(code))
        {
            code = await _employeeRepository.GetNextEmployeeCodeAsync(db, localToday.Year, ct);
        }
        else if (await _employeeRepository.ExistsByCodeAsync(db, code, null, ct))
        {
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.Conflict,
                $"Employee code '{code}' already exists.");
        }

        if (validated.Email is not null
            && await _employeeRepository.ExistsByEmailAsync(db, validated.Email, null, ct))
        {
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.Conflict,
                $"An employee or account with email '{validated.Email}' already exists.");
        }

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            var employee = new EmployeeEntity
            {
                CompanyId = company.CompanyId,
                EmployeeCode = code,
                EmployeeName = validated.EmployeeName,
                EmployeeEmail = validated.Email,
                Status = validated.Status,
                Role = AuthRepository.RoleEmployee,
                DateHired = validated.DateHired,
                Shift = validated.Shift,
                WorkingDays = validated.WorkingDays,
                FailedLoginAttempts = 0,
                CreatedAt = now,
                UpdatedAt = now
            };

            db.Employees.Add(employee);
            await db.SaveChangesAsync(ct);

            db.EmployeeSalaries.Add(new EmployeeSalaryEntity
            {
                EmployeeId = employee.EmployeeId,
                SalaryType = validated.SalaryType,
                BasicSalary = validated.BasicSalary,
                CreatedAt = now,
                UpdatedAt = now
            });

            db.EmployeeBenefits.Add(new EmployeeBenefitsEntity
            {
                EmployeeId = employee.EmployeeId,
                HasSss = validated.HasSss,
                SssAmount = validated.SssAmount,
                HasPhilHealth = validated.HasPhilHealth,
                PhilHealthAmount = validated.PhilHealthAmount,
                HasPagIbig = validated.HasPagIbig,
                PagIbigAmount = validated.PagIbigAmount,
                HasCashBond = validated.HasCashBond,
                CashBondAmount = validated.CashBondAmount,
                HasOthers = validated.HasOthers,
                OthersAmount = validated.OthersAmount,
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
                    shift = employee.Shift,
                    date_hired = employee.DateHired,
                    working_days = employee.WorkingDays,
                    salary_type = validated.SalaryType,
                    basic_salary = validated.BasicSalary
                }),
                CreatedAt = now
            });

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return ServiceResult<EmployeeDto>.Ok(await LoadDtoAsync(db, employee.EmployeeId, ct), auth);
        }
        catch (Exception ex) when (IsDatabasePersistenceException(ex))
        {
            return MapPersistenceError(ex, validated.Email, code);
        }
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
            .Include(e => e.Benefits)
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
        bool isAdminTarget = string.Equals(employee.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase);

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

        DateOnly localToday = DateOnly.FromDateTime(now.LocalDateTime);
        string effectiveSalaryType = string.IsNullOrWhiteSpace(request.SalaryType)
            ? (employee.Salary?.SalaryType ?? "MONTHLY")
            : request.SalaryType;

        var normalizedRequest = request with { SalaryType = effectiveSalaryType };
        if (!EmployeeValidator.TryValidateUpdate(normalizedRequest, localToday, out ValidatedEmployeeInput? validated, out string? validationError)
            || validated is null)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, validationError ?? "Invalid employee details.");
        }

        string code = string.IsNullOrWhiteSpace(request.EmployeeCode)
            ? employee.EmployeeCode
            : request.EmployeeCode.Trim().ToUpperInvariant();
        if (code.Length > 50)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "Employee code must be 50 characters or fewer.");
        }

        if (isSupervisor && string.IsNullOrWhiteSpace(validated.Email))
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "A valid email address is required for Supervisor accounts.");
        }

        if (await _employeeRepository.ExistsByCodeAsync(db, code, employeeId, ct))
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.Conflict, $"Employee code '{code}' already exists.");
        }

        if (validated.Email is not null
            && await _employeeRepository.ExistsByEmailAsync(db, validated.Email, employeeId, ct))
        {
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.Conflict,
                $"Another employee or account already uses email '{validated.Email}'.");
        }

        if (isAdminTarget && !string.Equals(validated.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
        {
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.Forbidden,
                "System Administrator accounts cannot be deactivated here.");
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
            shift = employee.Shift,
            date_hired = employee.DateHired,
            working_days = employee.WorkingDays,
            salary_type = employee.Salary?.SalaryType,
            basic_salary = employee.Salary?.BasicSalary
        });

        bool authIdentityOrStatusChanged = (isSupervisor || isAdminTarget) && (
            !string.Equals(employee.EmployeeEmail, validated.Email, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(employee.EmployeeName, validated.EmployeeName, StringComparison.Ordinal)
            || !string.Equals(employee.Status, validated.Status, StringComparison.OrdinalIgnoreCase));

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            if ((isSupervisor || isAdminTarget) && employee.AuthUserId.HasValue && authIdentityOrStatusChanged && _supabaseAuthClient is not null)
            {
                ServiceResult<bool> authUpdate = await _supabaseAuthClient.UpdateUserAsync(
                    _accessTokenProvider() ?? string.Empty,
                    employee.AuthUserId.Value,
                    validated.Email,
                    password: null,
                    role: null,
                    fullName: validated.EmployeeName,
                    isActive: string.Equals(validated.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase),
                    ct: ct);

                if (!authUpdate.IsSuccess)
                {
                    return ServiceResult<EmployeeDto>.Fail(authUpdate.ErrorCode, authUpdate.Message);
                }
            }

            employee.CompanyId = nextCompanyId;
            employee.EmployeeCode = code;
            employee.EmployeeName = validated.EmployeeName;
            employee.EmployeeEmail = validated.Email;
            employee.Status = validated.Status;
            employee.DateHired = validated.DateHired;
            employee.Shift = validated.Shift;
            employee.WorkingDays = validated.WorkingDays;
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

            if (isSupervisor && !string.Equals(validated.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            {
                await RevokeActiveSessionsAsync(db, employee.EmployeeId, now, ct);
            }

            if (employee.Salary is null)
            {
                db.EmployeeSalaries.Add(new EmployeeSalaryEntity
                {
                    EmployeeId = employee.EmployeeId,
                    SalaryType = validated.SalaryType,
                    BasicSalary = validated.BasicSalary,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            }
            else
            {
                employee.Salary.SalaryType = validated.SalaryType;
                employee.Salary.BasicSalary = validated.BasicSalary;
                employee.Salary.UpdatedAt = now;
            }

            if (employee.Benefits is null)
            {
                db.EmployeeBenefits.Add(new EmployeeBenefitsEntity
                {
                    EmployeeId = employee.EmployeeId,
                    HasSss = validated.HasSss,
                    SssAmount = validated.SssAmount,
                    HasPhilHealth = validated.HasPhilHealth,
                    PhilHealthAmount = validated.PhilHealthAmount,
                    HasPagIbig = validated.HasPagIbig,
                    PagIbigAmount = validated.PagIbigAmount,
                    HasCashBond = validated.HasCashBond,
                    CashBondAmount = validated.CashBondAmount,
                    HasOthers = validated.HasOthers,
                    OthersAmount = validated.OthersAmount,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            }
            else
            {
                employee.Benefits.HasSss = validated.HasSss;
                employee.Benefits.SssAmount = validated.SssAmount;
                employee.Benefits.HasPhilHealth = validated.HasPhilHealth;
                employee.Benefits.PhilHealthAmount = validated.PhilHealthAmount;
                employee.Benefits.HasPagIbig = validated.HasPagIbig;
                employee.Benefits.PagIbigAmount = validated.PagIbigAmount;
                employee.Benefits.HasCashBond = validated.HasCashBond;
                employee.Benefits.CashBondAmount = validated.CashBondAmount;
                employee.Benefits.HasOthers = validated.HasOthers;
                employee.Benefits.OthersAmount = validated.OthersAmount;
                employee.Benefits.UpdatedAt = now;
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
                    shift = employee.Shift,
                    date_hired = employee.DateHired,
                    working_days = employee.WorkingDays,
                    salary_type = validated.SalaryType,
                    basic_salary = validated.BasicSalary
                }),
                CreatedAt = now
            });

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return ServiceResult<EmployeeDto>.Ok(await LoadDtoAsync(db, employee.EmployeeId, ct), auth);
        }
        catch (Exception ex) when (IsDatabasePersistenceException(ex))
        {
            return MapPersistenceError(ex, validated.Email, code);
        }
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
        bool isAdminTarget = string.Equals(employee.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase);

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
        bool isAdminTarget = string.Equals(employee.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase);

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
        bool isAdminTarget = string.Equals(employee.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase);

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

            if (string.Equals(target.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase)
            && actor.IsAdmin
            && string.Equals(operation, "edit", StringComparison.OrdinalIgnoreCase))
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

        if (string.Equals(target.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase)
            && actor.IsAdmin
            && string.Equals(operation, "edit", StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = null;
            auditReason = null;
            return false;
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
            .Include(e => e.Benefits)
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
                    .Sum(a => a.Amount),
                e.DateHired,
                e.Shift,
                e.WorkingDays,
                e.Benefits != null && e.Benefits.HasSss,
                e.Benefits != null ? e.Benefits.SssAmount : 0m,
                e.Benefits != null && e.Benefits.HasPhilHealth,
                e.Benefits != null ? e.Benefits.PhilHealthAmount : 0m,
                e.Benefits != null && e.Benefits.HasPagIbig,
                e.Benefits != null ? e.Benefits.PagIbigAmount : 0m,
                e.Benefits != null && e.Benefits.HasCashBond,
                e.Benefits != null ? e.Benefits.CashBondAmount : 0m,
                e.Benefits != null && e.Benefits.HasOthers,
                e.Benefits != null ? e.Benefits.OthersAmount : 0m,
                e.Role))
            .SingleAsync(ct);
    }

    private static bool IsDatabasePersistenceException(Exception ex) =>
        ex is DbUpdateException || ex is NpgsqlException || ex is TimeoutException
        || FindInnerException<PostgresException>(ex) is not null
        || FindInnerException<NpgsqlException>(ex) is not null
        || FindInnerException<TimeoutException>(ex) is not null;

    private static ServiceResult<EmployeeDto> MapPersistenceError(Exception ex, string? email, string employeeCode)
    {
        PostgresException? pgEx = FindInnerException<PostgresException>(ex);
        if (pgEx is not null)
        {
            switch (pgEx.SqlState)
            {
                case PostgresErrorCodes.UniqueViolation:
                {
                    string hint = $"{pgEx.ConstraintName} {pgEx.ColumnName} {pgEx.Detail}".ToLowerInvariant();
                    if (hint.Contains("email"))
                    {
                        return ServiceResult<EmployeeDto>.Fail(
                            ServiceErrorCode.Conflict,
                            $"An employee or account with email '{email}' already exists.");
                    }

                    if (hint.Contains("code"))
                    {
                        return ServiceResult<EmployeeDto>.Fail(
                            ServiceErrorCode.Conflict,
                            $"Employee code '{employeeCode}' already exists.");
                    }

                    return ServiceResult<EmployeeDto>.Fail(
                        ServiceErrorCode.Conflict,
                        "An employee with the same email or employee code already exists.");
                }
                case PostgresErrorCodes.CheckViolation:
                    return ServiceResult<EmployeeDto>.Fail(
                        ServiceErrorCode.ValidationError,
                        "One or more employee fields failed database validation constraints.");
                case PostgresErrorCodes.UndefinedColumn:
                case PostgresErrorCodes.UndefinedTable:
                    return ServiceResult<EmployeeDto>.Fail(
                        ServiceErrorCode.ValidationError,
                        "The database schema is missing a required employee update. Apply the latest database migration and try again.");
            }
        }

        if (ex is TimeoutException || FindInnerException<TimeoutException>(ex) is not null
            || ex is NpgsqlException || FindInnerException<NpgsqlException>(ex) is not null)
        {
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Unable to save the employee due to a database connection or timeout issue. Please try again.");
        }

        return ServiceResult<EmployeeDto>.Fail(
            ServiceErrorCode.ValidationError,
            "Unable to save the employee to the database. Please try again.");
    }

    private static TException? FindInnerException<TException>(Exception? ex) where TException : Exception
    {
        while (ex is not null)
        {
            if (ex is TException match)
            {
                return match;
            }

            ex = ex.InnerException;
        }

        return null;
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
