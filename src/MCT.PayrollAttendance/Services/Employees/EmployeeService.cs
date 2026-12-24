using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Services.Employees;

/// <summary>BasicSalary is the daily rate. Recalculated is only set by a save that changed the shift.</summary>
public sealed record EmployeeDto(
    long EmployeeId,
    IReadOnlyList<AssignedCompanyInfo> AssignedCompanies,
    string CompanyNames,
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
    string Role = AuthRepository.RoleEmployee,
    bool HasWithholdingTax = false,
    decimal WithholdingTaxAmount = 0m,
    short RestDays = 65,
    long? ShiftId = null,
    string? ShiftName = null,
    RecalculationResult? Recalculated = null)
{
    public long? CompanyId => AssignedCompanies.Count > 0 ? AssignedCompanies[0].CompanyId : null;
    public string CompanyName => CompanyNames;
}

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

/// <summary>A null shift means the company's default.</summary>
public sealed record CreateEmployeeRequest(
    IReadOnlyList<long> CompanyIds,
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
    string Role = AuthRepository.RoleEmployee,
    bool HasWithholdingTax = false,
    decimal WithholdingTaxAmount = 0m,
    short RestDays = 65,
    long? ShiftId = null)
{
    public CreateEmployeeRequest(
        long CompanyId,
        string EmployeeCode,
        string EmployeeName,
        string? Email,
        decimal BasicSalary,
        string Status = "ACTIVE",
        string? RequestedRole = null,
        string? RequestedPassword = null,
        short RestDays = 65,
        long? ShiftId = null)
        : this(
            CompanyId > 0 ? [CompanyId] : [],
            EmployeeCode,
            EmployeeName,
            Email,
            "DAILY",
            BasicSalary,
            Status,
            RequestedRole,
            RequestedPassword,
            RestDays: RestDays,
            ShiftId: ShiftId)
    {
    }
}

/// <summary>A null shift keeps the current one, or uses the default of the company the employee moves to.</summary>
public sealed record UpdateEmployeeRequest(
    long? ActiveCompanyId,
    string EmployeeCode,
    string EmployeeName,
    string? Email,
    string SalaryType,
    decimal BasicSalary,
    string Status,
    IReadOnlyList<long>? CompanyIds = null,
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
    string Role = AuthRepository.RoleEmployee,
    bool HasWithholdingTax = false,
    decimal WithholdingTaxAmount = 0m,
    short? RestDays = null,
    long? ShiftId = null)
{
    public UpdateEmployeeRequest(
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
        long? ShiftId = null)
        : this(
            ActiveCompanyId,
            EmployeeCode,
            EmployeeName,
            Email,
            "DAILY",
            BasicSalary,
            Status,
            TargetCompanyId.HasValue ? [TargetCompanyId.Value] : null,
            RequestedRole,
            RequestedPassword,
            RestDays: RestDays,
            ShiftId: ShiftId)
    {
    }
}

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
        IReadOnlyList<long> targetCompanyIds,
        bool keepInactive = false,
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
            .Include(e => e.EmployeeCompanies)
                .ThenInclude(ec => ec.Company)
            .Include(e => e.AssignedShift)
            .Include(e => e.Salary)
            .Include(e => e.Benefits)
            .Include(e => e.Allowances.Where(a => a.Status == "ACTIVE"))
            .AsQueryable();

        if (auth.Actor.IsSupervisor)
        {
            long scopedCompanyId = companyIdFilter!.Value;
            query = query.Where(e =>
                e.Role != AuthRepository.RoleAdmin
                && e.EmployeeCompanies.Any(ec => ec.CompanyId == scopedCompanyId));
        }
        else if (companyIdFilter.HasValue)
        {
            long targetCompanyId = companyIdFilter.Value;
            query = query.Where(e => e.EmployeeCompanies.Any(ec => ec.CompanyId == targetCompanyId));
        }

        IReadOnlyCollection<long>? visibleCompanyIds = auth.Actor.IsSupervisor
            ? auth.Actor.AssignedCompanyIds
            : null;

        var entities = await query
            .OrderBy(e => e.EmployeeName)
            .ToListAsync(ct);

        var list = entities
            .Select(e => MapToDto(e, visibleCompanyIds))
            .ToList();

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
            .Include(e => e.Salary)
            .Include(e => e.Benefits)
            .Include(e => e.Allowances.Where(a => a.Status == "ACTIVE"))
            .Include(e => e.EmployeeCompanies)
                .ThenInclude(ec => ec.Company)
            .FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);

        if (employeeEntity is null)
        {
            return ServiceResult<EmployeeProfileDto>.Fail(ServiceErrorCode.NotFound, "Employee record not found.");
        }

        if (auth.Actor.IsSupervisor
            && !employeeEntity.EmployeeCompanies.Any(ec => ec.CompanyId == activeCompanyId))
        {
            return ServiceResult<EmployeeProfileDto>.Fail(
                ServiceErrorCode.Forbidden,
                "You do not have permission to view an employee outside your active company.");
        }

        IReadOnlyCollection<long>? visibleCompanyIds = auth.Actor.IsSupervisor
            ? auth.Actor.AssignedCompanyIds
            : null;
        var dto = MapToDto(employeeEntity, visibleCompanyIds);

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

        decimal estimatedTax = employeeEntity.Benefits is { HasWithholdingTax: true } bTax
            ? bTax.WithholdingTaxAmount
            : ComputeTax(taxBrackets, taxable);

        return ServiceResult<EmployeeProfileDto>.Ok(
            new EmployeeProfileDto(dto, attendance, deductions, payrollHistory, sss, philHealth, pagIbig, estimatedTax),
            auth);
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
        List<long> requestedCompanyIds = (request.CompanyIds ?? [])
            .Where(id => id > 0)
            .Distinct()
            .ToList();

        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageEmployees,
            targetCompanyId: requestedCompanyIds.Count > 0 ? requestedCompanyIds[0] : null,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<EmployeeDto>.FromAuthorizationFailure(auth);
        }

        long? auditCompanyId = auth.Actor.IsSupervisor
            ? auth.Actor.ActiveCompanyId
            : (requestedCompanyIds.Count == 1 ? requestedCompanyIds[0] : (long?)null);

        // Prevent creating login credentials or non-EMPLOYEE roles through Employee Management.
        if (!string.IsNullOrWhiteSpace(request.RequestedRole)
            && !string.Equals(request.RequestedRole.Trim(), AuthRepository.RoleEmployee, StringComparison.OrdinalIgnoreCase))
        {
            await WriteEscalationAuditAsync(auth.Actor, auditCompanyId, null, "attempt_create_non_employee_role", ct);
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Regular employee management only creates EMPLOYEE records without login roles.");
        }

        if (!string.IsNullOrWhiteSpace(request.RequestedPassword))
        {
            await WriteEscalationAuditAsync(auth.Actor, auditCompanyId, null, "attempt_set_employee_password", ct);
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Regular EMPLOYEE records cannot have login passwords.");
        }

        if (auth.Actor.IsSupervisor)
        {
            if (!auth.Actor.ActiveCompanyId.HasValue)
            {
                return ServiceResult<EmployeeDto>.Fail(
                    ServiceErrorCode.Forbidden,
                    "An active assigned company is required to create an employee.");
            }

            if (requestedCompanyIds.Count == 0)
            {
                requestedCompanyIds = [auth.Actor.ActiveCompanyId.Value];
            }
            else if (requestedCompanyIds.Count > 1 || requestedCompanyIds[0] != auth.Actor.ActiveCompanyId.Value)
            {
                await WriteEscalationAuditAsync(auth.Actor, requestedCompanyIds[0], null, "supervisor_cross_company_employee_create", ct);
                return ServiceResult<EmployeeDto>.Fail(
                    ServiceErrorCode.Forbidden,
                    "Supervisors can only create employees in their active assigned company.");
            }
        }

        if (request.RestDays is < 0 or > 126)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "Choose at least one working day.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateOnly localToday = DateOnly.FromDateTime(now.LocalDateTime);

        if (!EmployeeValidator.TryValidateCreate(request, localToday, out ValidatedEmployeeInput? validated, out string? validationError)
            || validated is null)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, validationError ?? "Invalid employee details.");
        }

        bool isActiveStatus = string.Equals(validated.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase);
        if (isActiveStatus && requestedCompanyIds.Count == 0)
        {
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Select at least one active company for an ACTIVE employee.");
        }

        await using var db = _contextFactory();

        if (requestedCompanyIds.Count > 0)
        {
            List<long> activeFoundIds = await db.Companies
                .AsNoTracking()
                .Where(c => requestedCompanyIds.Contains(c.CompanyId) && c.IsActive)
                .Select(c => c.CompanyId)
                .ToListAsync(ct);

            if (activeFoundIds.Count != requestedCompanyIds.Count)
            {
                return ServiceResult<EmployeeDto>.Fail(
                    ServiceErrorCode.ValidationError,
                    "One or more selected companies do not exist or are inactive.");
            }
        }

        bool autoGenerateCode = string.IsNullOrWhiteSpace(validated.EmployeeCode);
        string code = validated.EmployeeCode;
        if (!autoGenerateCode && await _employeeRepository.ExistsByCodeAsync(db, code, null, ct))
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

        ShiftEntity? assignedShift = null;
        if (requestedCompanyIds.Count > 0)
        {
            CompanyShifts shifts = await CompanyShifts.LoadAsync(db, requestedCompanyIds[0], ct);
            if (request.ShiftId is not null && shifts.Find(request.ShiftId) is null)
            {
                return OtherCompanyShift();
            }
            assignedShift = shifts.ForOrNull(request.ShiftId);
        }
        else if (request.ShiftId is not null)
        {
            return OtherCompanyShift();
        }

        const int maxCodeRetries = 3;
        for (int attempt = 0; attempt < maxCodeRetries; attempt++)
        {
            if (autoGenerateCode)
            {
                code = await _employeeRepository.GetNextEmployeeCodeAsync(db, localToday.Year, ct);
            }

            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

                var employee = new EmployeeEntity
                {
                    EmployeeCode = code,
                    EmployeeName = validated.EmployeeName,
                    EmployeeEmail = validated.Email,
                    Status = validated.Status,
                    Role = AuthRepository.RoleEmployee,
                    RestDays = request.RestDays,
                    ShiftId = assignedShift?.ShiftId,
                    DateHired = validated.DateHired,
                    Shift = validated.Shift,
                    WorkingDays = validated.WorkingDays,
                    FailedLoginAttempts = 0,
                    CreatedAt = now,
                    UpdatedAt = now
                };

                db.Employees.Add(employee);
                await db.SaveChangesAsync(ct);

                foreach (long companyId in requestedCompanyIds)
                {
                    db.EmployeeCompanies.Add(new EmployeeCompanyEntity
                    {
                        EmployeeId = employee.EmployeeId,
                        CompanyId = companyId,
                        CreatedAt = now
                    });
                }

                db.EmployeeSalaries.Add(new EmployeeSalaryEntity
                {
                    EmployeeId = employee.EmployeeId,
                    SalaryType = "DAILY",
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
                    HasWithholdingTax = validated.HasWithholdingTax,
                    WithholdingTaxAmount = validated.WithholdingTaxAmount,
                    CreatedAt = now,
                    UpdatedAt = now
                });

                db.AuditLogs.Add(new AuditLogEntity
                {
                    EmployeeId = auth.Actor.EmployeeId,
                    CompanyId = requestedCompanyIds.Count == 1 ? requestedCompanyIds[0] : null,
                    Module = AuditModuleEmployee,
                    Action = "CREATE",
                    TableName = "employees",
                    RecordId = employee.EmployeeId,
                    OldValues = null,
                    NewValues = JsonSerializer.Serialize(new
                    {
                        employee_id = employee.EmployeeId,
                        company_ids = requestedCompanyIds,
                        employee_code = employee.EmployeeCode,
                        employee_name = employee.EmployeeName,
                        status = employee.Status,
                        shift = employee.Shift,
                        date_hired = employee.DateHired,
                        working_days = employee.WorkingDays,
                        salary_type = validated.SalaryType,
                        basic_salary = validated.BasicSalary,
                        has_withholding_tax = validated.HasWithholdingTax,
                        withholding_tax_amount = validated.WithholdingTaxAmount
                    }),
                    CreatedAt = now
                });

                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);

                IReadOnlyCollection<long>? visibleCompanyIds = auth.Actor.IsSupervisor
                    ? auth.Actor.AssignedCompanyIds
                    : null;
                return ServiceResult<EmployeeDto>.Ok(await LoadDtoAsync(db, employee.EmployeeId, visibleCompanyIds, ct), auth);
            }
            catch (Exception ex) when (autoGenerateCode && attempt < maxCodeRetries - 1 && IsEmployeeCodeUniqueViolation(ex))
            {
                db.ChangeTracker.Clear();
            }
            catch (Exception ex) when (IsDatabasePersistenceException(ex))
            {
                return MapPersistenceError(ex, validated.Email, code);
            }
        }

        return ServiceResult<EmployeeDto>.Fail(
            ServiceErrorCode.Conflict,
            "Unable to generate a unique employee code after multiple attempts. Please try again.");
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

        EmployeeEntity? employee;
        if (db.Database.IsNpgsql())
        {
            employee = await db.Employees
                .FromSqlInterpolated($"SELECT * FROM employees WHERE employee_id = {employeeId} FOR UPDATE")
                .FirstOrDefaultAsync(ct);

            if (employee is not null)
            {
                await db.Entry(employee).Reference(e => e.Salary).LoadAsync(ct);
                await db.Entry(employee).Reference(e => e.Benefits).LoadAsync(ct);
                await db.Entry(employee).Reference(e => e.AssignedShift).LoadAsync(ct);
                await db.Entry(employee).Collection(e => e.EmployeeCompanies).Query().Include(ec => ec.Company).LoadAsync(ct);
            }
        }
        else
        {
            employee = await db.Employees
                .Include(e => e.Salary)
                .Include(e => e.Benefits)
                .Include(e => e.AssignedShift)
                .Include(e => e.EmployeeCompanies)
                    .ThenInclude(ec => ec.Company)
                .FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);
        }

        if (employee is null)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.NotFound, "Employee was not found.");
        }

        if (TryValidateTargetRoleAccess(auth.Actor, employee, "edit", out string? roleDenialMessage, out string? roleAuditReason))
        {
            await tx.RollbackAsync(ct);
            await WriteEscalationAuditAsync(auth.Actor, request.ActiveCompanyId, employeeId, roleAuditReason!, ct);
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.Forbidden, roleDenialMessage!);
        }

        bool isSupervisor = string.Equals(employee.Role, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase);
        bool isAdminTarget = string.Equals(employee.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase);

        if (auth.Actor.IsSupervisor && !employee.EmployeeCompanies.Any(ec => ec.CompanyId == request.ActiveCompanyId))
        {
            await tx.RollbackAsync(ct);
            await WriteEscalationAuditAsync(auth.Actor, request.ActiveCompanyId, employeeId, "supervisor_cross_company_employee_edit", ct);
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.Forbidden,
                "You can only edit employees in your active assigned company.");
        }

        if (request.RestDays is < 0 or > 126)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "Choose at least one working day.");
        }

        DateOnly localToday = DateOnly.FromDateTime(now.LocalDateTime);
        string effectiveSalaryType = string.IsNullOrWhiteSpace(request.SalaryType)
            ? (employee.Salary?.SalaryType ?? "DAILY")
            : request.SalaryType;

        var normalizedRequest = request with { SalaryType = effectiveSalaryType };
        if (!EmployeeValidator.TryValidateUpdate(normalizedRequest, localToday, out ValidatedEmployeeInput? validated, out string? validationError, requireEmployeeCode: true)
            || validated is null)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, validationError ?? "Invalid employee details.");
        }

        string code = validated.EmployeeCode;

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

        List<long> currentCompanyIds = employee.EmployeeCompanies.Select(ec => ec.CompanyId).OrderBy(id => id).ToList();
        List<long> finalCompanyIds;

        if (auth.Actor.IsSupervisor)
        {
            IReadOnlyList<long> actorAssigned = auth.Actor.AssignedCompanyIds;
            List<long> preservedOtherIds = currentCompanyIds.Where(id => !actorAssigned.Contains(id)).ToList();

            if (request.CompanyIds is not null)
            {
                List<long> requestedIds = request.CompanyIds.Where(id => id > 0).Distinct().ToList();
                if (requestedIds.Any(id => !actorAssigned.Contains(id)))
                {
                    await tx.RollbackAsync(ct);
                    await WriteEscalationAuditAsync(auth.Actor, request.ActiveCompanyId, employeeId, "supervisor_employee_transfer_denied", ct);
                    return ServiceResult<EmployeeDto>.Fail(
                        ServiceErrorCode.Forbidden,
                        "Supervisors cannot assign or remove companies they do not belong to.");
                }

                finalCompanyIds = preservedOtherIds.Union(requestedIds).Distinct().OrderBy(id => id).ToList();
            }
            else
            {
                finalCompanyIds = currentCompanyIds;
            }
        }
        else
        {
            finalCompanyIds = request.CompanyIds is not null
                ? request.CompanyIds.Where(id => id > 0).Distinct().OrderBy(id => id).ToList()
                : currentCompanyIds;
        }

        bool isActiveStatus = string.Equals(validated.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase);
        if (isActiveStatus && finalCompanyIds.Count == 0)
        {
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Select at least one active company for an ACTIVE employee.");
        }

        if (finalCompanyIds.Count > 0)
        {
            List<long> addedIds = finalCompanyIds.Except(currentCompanyIds).ToList();
            if (addedIds.Count > 0)
            {
                List<long> activeAdded = await db.Companies
                    .AsNoTracking()
                    .Where(c => addedIds.Contains(c.CompanyId) && c.IsActive)
                    .Select(c => c.CompanyId)
                    .ToListAsync(ct);

                if (activeAdded.Count != addedIds.Count)
                {
                    return ServiceResult<EmployeeDto>.Fail(
                        ServiceErrorCode.ValidationError,
                        "One or more selected companies do not exist or are inactive.");
                }
            }
        }

        long? currentPrimaryCompanyId = currentCompanyIds.Count > 0 ? currentCompanyIds[0] : null;
        long? nextCompanyId = finalCompanyIds.Count > 0 ? finalCompanyIds[0] : null;
        CompanyShifts? shifts = nextCompanyId is { } shiftCompanyId ? await CompanyShifts.LoadAsync(db, shiftCompanyId, ct) : null;
        if (request.ShiftId is not null && shifts?.Find(request.ShiftId) is null)
        {
            return OtherCompanyShift();
        }

        // Someone moved to another company starts on its default shift, unless one of its shifts was chosen.
        bool moved = nextCompanyId != currentPrimaryCompanyId;
        long? oldShiftId = moved || shifts is null ? null : shifts.ForOrNull(employee.ShiftId)?.ShiftId;
        ShiftEntity? shift = shifts?.ForOrNull(request.ShiftId ?? (moved ? null : employee.ShiftId));

        string oldSnapshot = JsonSerializer.Serialize(new
        {
            company_ids = currentCompanyIds,
            employee_code = employee.EmployeeCode,
            employee_name = employee.EmployeeName,
            status = employee.Status,
            shift = employee.Shift,
            rest_days = employee.RestDays,
            assigned_shift = employee.AssignedShift?.ShiftName,
            date_hired = employee.DateHired,
            working_days = employee.WorkingDays,
            salary_type = employee.Salary?.SalaryType,
            basic_salary = employee.Salary?.BasicSalary,
            has_withholding_tax = employee.Benefits?.HasWithholdingTax ?? false,
            withholding_tax_amount = employee.Benefits?.WithholdingTaxAmount ?? 0m
        });

        bool authIdentityOrStatusChanged = (isSupervisor || isAdminTarget) && (
            !string.Equals(employee.EmployeeEmail, validated.Email, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(employee.EmployeeName, validated.EmployeeName, StringComparison.Ordinal)
            || !string.Equals(employee.Status, validated.Status, StringComparison.OrdinalIgnoreCase));

        try
        {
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

            employee.EmployeeCode = code;
            employee.EmployeeName = validated.EmployeeName;
            employee.EmployeeEmail = validated.Email;
            employee.Status = validated.Status;
            employee.DateHired = validated.DateHired;
            employee.Shift = validated.Shift;
            employee.ShiftId = shift?.ShiftId;
            employee.RestDays = request.RestDays ?? employee.RestDays;
            employee.WorkingDays = validated.WorkingDays;
            employee.UpdatedAt = now;

            var finalSet = finalCompanyIds.ToHashSet();
            var linksToRemove = employee.EmployeeCompanies.Where(ec => !finalSet.Contains(ec.CompanyId)).ToList();
            if (linksToRemove.Count > 0)
            {
                db.EmployeeCompanies.RemoveRange(linksToRemove);
            }

            foreach (long cid in finalCompanyIds)
            {
                if (!employee.EmployeeCompanies.Any(ec => ec.CompanyId == cid))
                {
                    db.EmployeeCompanies.Add(new EmployeeCompanyEntity
                    {
                        EmployeeId = employee.EmployeeId,
                        CompanyId = cid,
                        CreatedAt = now
                    });
                }
            }

            if (isSupervisor && !isActiveStatus)
            {
                await RevokeActiveSessionsAsync(db, employee.EmployeeId, now, ct);
            }

            if (employee.Salary is null)
            {
                db.EmployeeSalaries.Add(new EmployeeSalaryEntity
                {
                    EmployeeId = employee.EmployeeId,
                    SalaryType = "DAILY",
                    BasicSalary = validated.BasicSalary,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            }
            else
            {
                employee.Salary.SalaryType = "DAILY";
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
                    HasWithholdingTax = validated.HasWithholdingTax,
                    WithholdingTaxAmount = validated.WithholdingTaxAmount,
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
                employee.Benefits.HasWithholdingTax = validated.HasWithholdingTax;
                employee.Benefits.WithholdingTaxAmount = validated.WithholdingTaxAmount;
                employee.Benefits.UpdatedAt = now;
            }

            db.AuditLogs.Add(new AuditLogEntity
            {
                EmployeeId = auth.Actor.EmployeeId,
                CompanyId = request.ActiveCompanyId ?? (finalCompanyIds.Count == 1 ? finalCompanyIds[0] : null),
                Module = AuditModuleEmployee,
                Action = "UPDATE",
                TableName = "employees",
                RecordId = employee.EmployeeId,
                OldValues = oldSnapshot,
                NewValues = JsonSerializer.Serialize(new
                {
                    company_ids = finalCompanyIds,
                    employee_code = employee.EmployeeCode,
                    employee_name = employee.EmployeeName,
                    status = employee.Status,
                    shift = employee.Shift,
                    assigned_shift = shift?.ShiftName,
                    rest_days = employee.RestDays,
                    date_hired = employee.DateHired,
                    working_days = employee.WorkingDays,
                    salary_type = "DAILY",
                    basic_salary = validated.BasicSalary,
                    has_withholding_tax = validated.HasWithholdingTax,
                    withholding_tax_amount = validated.WithholdingTaxAmount
                }),
                CreatedAt = now
            });

            await db.SaveChangesAsync(ct);
            RecalculationResult? recalculated = shift is null || shift.ShiftId == oldShiftId
                ? null
                : await AttendanceRecalculator.RunAsync(db, shift.CompanyId, shift, [employeeId], auth.Actor.EmployeeId, now, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            IReadOnlyCollection<long>? visibleCompanyIds = auth.Actor.IsSupervisor
                ? auth.Actor.AssignedCompanyIds
                : null;
            return ServiceResult<EmployeeDto>.Ok(
                (await LoadDtoAsync(db, employee.EmployeeId, visibleCompanyIds, ct)) with { Recalculated = recalculated },
                auth);
        }
        catch (Exception ex) when (IsDatabasePersistenceException(ex))
        {
            return MapPersistenceError(ex, validated.Email, code);
        }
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
            .Include(e => e.EmployeeCompanies)
                .ThenInclude(ec => ec.Company)
            .FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);

        if (employee is null)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.NotFound, "Employee was not found.");
        }

        if (TryValidateTargetRoleAccess(auth.Actor, employee, "toggle", out string? roleDenialMessage, out string? roleAuditReason))
        {
            await WriteEscalationAuditAsync(auth.Actor, activeCompanyId, employeeId, roleAuditReason!, ct);
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.Forbidden, roleDenialMessage!);
        }

        bool isSupervisor = string.Equals(employee.Role, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase);

        if (auth.Actor.IsSupervisor)
        {
            if (!employee.EmployeeCompanies.Any(ec => ec.CompanyId == activeCompanyId))
            {
                await WriteEscalationAuditAsync(auth.Actor, activeCompanyId, employeeId, "supervisor_cross_company_employee_toggle", ct);
                return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.Forbidden, "You can only manage employees in your active assigned company.");
            }

            if (!isActive && employee.EmployeeCompanies.Any(ec => !auth.Actor.AssignedCompanyIds.Contains(ec.CompanyId)))
            {
                await WriteEscalationAuditAsync(auth.Actor, activeCompanyId, employeeId, "supervisor_deactivate_multi_company_employee_denied", ct);
                return ServiceResult<EmployeeDto>.Fail(
                    ServiceErrorCode.Forbidden,
                    "You cannot deactivate an employee who is also assigned to companies outside your scope.");
            }
        }

        if (isActive)
        {
            bool hasActiveAssignedCompany = employee.EmployeeCompanies.Any(ec => ec.Company is not null && ec.Company.IsActive);

            if (!hasActiveAssignedCompany)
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
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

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

        employee.Status = newStatus;
        if (isActive && employee.ShiftId is null)
        {
            long? primaryActiveCompanyId = employee.EmployeeCompanies
                .Where(ec => ec.Company is not null && ec.Company.IsActive)
                .Select(ec => (long?)ec.CompanyId)
                .FirstOrDefault();
            if (primaryActiveCompanyId.HasValue)
            {
                employee.ShiftId = (await CompanyShifts.LoadAsync(db, primaryActiveCompanyId.Value, ct)).DefaultOrNull?.ShiftId;
            }
        }
        employee.UpdatedAt = now;

        if (isSupervisor && !isActive)
        {
            await RevokeActiveSessionsAsync(db, employee.EmployeeId, now, ct);
        }

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = activeCompanyId,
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

        IReadOnlyCollection<long>? visibleCompanyIds = auth.Actor.IsSupervisor
            ? auth.Actor.AssignedCompanyIds
            : null;
        return ServiceResult<EmployeeDto>.Ok(await LoadDtoAsync(db, employee.EmployeeId, visibleCompanyIds, ct), auth);
    }

    public Task<ServiceResult<EmployeeDto>> ReassignCompanyAsync(
        string? sessionToken,
        long employeeId,
        IReadOnlyList<long> targetCompanyIds,
        bool keepInactive = false,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => ReassignCompanyCoreAsync(sessionToken, employeeId, targetCompanyIds, keepInactive, ct));

    public Task<ServiceResult<EmployeeDto>> ReassignCompanyAsync(
        string? sessionToken,
        long employeeId,
        long targetCompanyId,
        bool keepInactive = false,
        CancellationToken ct = default) =>
        ReassignCompanyAsync(sessionToken, employeeId, [targetCompanyId], keepInactive, ct);

    private async Task<ServiceResult<EmployeeDto>> ReassignCompanyCoreAsync(
        string? sessionToken,
        long employeeId,
        IReadOnlyList<long> targetCompanyIds,
        bool keepInactive,
        CancellationToken ct)
    {
        List<long> distinctTargetIds = (targetCompanyIds ?? [])
            .Where(id => id > 0)
            .Distinct()
            .OrderBy(id => id)
            .ToList();

        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ReassignEmployees,
            targetCompanyId: distinctTargetIds.Count > 0 ? distinctTargetIds[0] : null,
            targetRecordId: employeeId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<EmployeeDto>.FromAuthorizationFailure(auth);
        }

        if (distinctTargetIds.Count == 0)
        {
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Select at least one active company for reassignment.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        EmployeeEntity? employee = await db.Employees
            .Include(e => e.EmployeeCompanies)
            .Include(e => e.AssignedShift)
            .FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);
        if (employee is null)
        {
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.NotFound, "Employee was not found.");
        }

        if (TryValidateTargetRoleAccess(auth.Actor, employee, "reassign", out string? roleDenialMessage, out string? roleAuditReason))
        {
            await WriteEscalationAuditAsync(auth.Actor, null, employeeId, roleAuditReason!, ct);
            return ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.Forbidden, roleDenialMessage!);
        }

        bool isSupervisor = string.Equals(employee.Role, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase);
        bool isAdminTarget = string.Equals(employee.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase);

        List<long> activeTargetIds = await db.Companies
            .AsNoTracking()
            .Where(c => distinctTargetIds.Contains(c.CompanyId) && c.IsActive)
            .Select(c => c.CompanyId)
            .ToListAsync(ct);

        if (activeTargetIds.Count != distinctTargetIds.Count)
        {
            return ServiceResult<EmployeeDto>.Fail(
                ServiceErrorCode.ValidationError,
                "One or more target companies do not exist or are inactive.");
        }

        List<long> oldCompanyIds = employee.EmployeeCompanies.Select(ec => ec.CompanyId).OrderBy(id => id).ToList();
        long? oldPrimaryCompanyId = oldCompanyIds.Count > 0 ? oldCompanyIds[0] : null;
        long targetPrimaryCompanyId = distinctTargetIds[0];
        string oldStatus = employee.Status;
        string? oldShift = employee.AssignedShift?.ShiftName;
        bool isCurrentlyInactive = string.Equals(employee.Status, "INACTIVE", StringComparison.OrdinalIgnoreCase);
        bool willReactivate = isCurrentlyInactive && (isAdminTarget || isSupervisor || !keepInactive);

        if ((isSupervisor || isAdminTarget) && willReactivate && employee.AuthUserId.HasValue && _supabaseAuthClient is not null)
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

        CompanyShifts shifts = await CompanyShifts.LoadAsync(db, targetPrimaryCompanyId, ct);
        ShiftEntity? shift = oldPrimaryCompanyId == targetPrimaryCompanyId ? shifts.ForOrNull(employee.ShiftId) : shifts.DefaultOrNull;
        employee.ShiftId = shift?.ShiftId;

        if (willReactivate)
        {
            employee.Status = "ACTIVE";
        }
        employee.UpdatedAt = now;

        List<EmployeeCompanyEntity> existingLinks = employee.EmployeeCompanies.ToList();
        if (existingLinks.Count > 0)
        {
            db.EmployeeCompanies.RemoveRange(existingLinks);
        }

        foreach (long cid in distinctTargetIds)
        {
            db.EmployeeCompanies.Add(new EmployeeCompanyEntity
            {
                EmployeeId = employee.EmployeeId,
                CompanyId = cid,
                CreatedAt = now
            });
        }

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = distinctTargetIds.Count == 1 ? distinctTargetIds[0] : null,
            Module = AuditModuleEmployee,
            Action = "REASSIGN",
            TableName = "employees",
            RecordId = employee.EmployeeId,
            OldValues = JsonSerializer.Serialize(new { company_ids = oldCompanyIds, status = oldStatus, shift = oldShift }),
            NewValues = JsonSerializer.Serialize(new { company_ids = distinctTargetIds, status = employee.Status, shift = shift?.ShiftName }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);

        // Days recorded during an earlier stay in this company follow the shift worked there now.
        RecalculationResult? recalculated = oldPrimaryCompanyId == targetPrimaryCompanyId || shift is null
            ? null
            : await AttendanceRecalculator.RunAsync(db, targetPrimaryCompanyId, shift, [employeeId], auth.Actor.EmployeeId, now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<EmployeeDto>.Ok(
            (await LoadDtoAsync(db, employee.EmployeeId, null, ct)) with { Recalculated = recalculated },
            auth);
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

        EmployeeEntity? employee = await db.Employees
            .Include(e => e.EmployeeCompanies)
            .FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);
        if (employee is null)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.NotFound, "Employee was not found.");
        }

        if (TryValidateTargetRoleAccess(auth.Actor, employee, "delete", out string? roleDenialMessage, out string? roleAuditReason))
        {
            await WriteEscalationAuditAsync(auth.Actor, activeCompanyId, employeeId, roleAuditReason!, ct);
            return ServiceResult<bool>.Fail(ServiceErrorCode.Forbidden, roleDenialMessage!);
        }

        bool isSupervisor = string.Equals(employee.Role, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase);

        if (auth.Actor.IsSupervisor)
        {
            if (!employee.EmployeeCompanies.Any(ec => ec.CompanyId == activeCompanyId))
            {
                await WriteEscalationAuditAsync(auth.Actor, activeCompanyId, employeeId, "supervisor_cross_company_employee_delete", ct);
                return ServiceResult<bool>.Fail(
                    ServiceErrorCode.Forbidden,
                    "You can only delete employees in your active assigned company.");
            }

            if (employee.EmployeeCompanies.Any(ec => !auth.Actor.AssignedCompanyIds.Contains(ec.CompanyId)))
            {
                await WriteEscalationAuditAsync(auth.Actor, activeCompanyId, employeeId, "supervisor_delete_multi_company_employee_denied", ct);
                return ServiceResult<bool>.Fail(
                    ServiceErrorCode.Forbidden,
                    "You cannot delete an employee who is also assigned to companies outside your scope.");
            }
        }

        List<long> companyIds = employee.EmployeeCompanies.Select(ec => ec.CompanyId).OrderBy(id => id).ToList();
        string oldSnapshot = JsonSerializer.Serialize(new
        {
            employee_id = employee.EmployeeId,
            company_ids = companyIds,
            employee_code = employee.EmployeeCode,
            employee_name = employee.EmployeeName,
            status = employee.Status
        });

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
            CompanyId = activeCompanyId ?? (companyIds.Count == 1 ? companyIds[0] : null),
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

        if (string.Equals(target.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase)
            && actor.IsAdmin
            && (string.Equals(operation, "edit", StringComparison.OrdinalIgnoreCase)
                || string.Equals(operation, "reassign", StringComparison.OrdinalIgnoreCase)))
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

    private static ServiceResult<EmployeeDto> OtherCompanyShift() =>
        ServiceResult<EmployeeDto>.Fail(ServiceErrorCode.ValidationError, "Choose a shift that belongs to the employee's company.");

    private static string NormalizeEmployeeStatus(string? status)
    {
        string normalized = (status ?? "ACTIVE").Trim().ToUpperInvariant();
        return normalized is "ACTIVE" or "INACTIVE" or "RESIGNED" or "TERMINATED" ? normalized : "ACTIVE";
    }

    private static async Task<EmployeeDto> LoadDtoAsync(
        PayrollDbContext db,
        long employeeId,
        IReadOnlyCollection<long>? visibleCompanyIds,
        CancellationToken ct)
    {
        var entity = await db.Employees
            .AsNoTracking()
            .Include(e => e.EmployeeCompanies)
                .ThenInclude(ec => ec.Company)
            .Include(e => e.AssignedShift)
            .Include(e => e.Salary)
            .Include(e => e.Benefits)
            .Include(e => e.Allowances.Where(a => a.Status == "ACTIVE"))
            .SingleAsync(e => e.EmployeeId == employeeId, ct);

        return MapToDto(entity, visibleCompanyIds);
    }

    private static EmployeeDto MapToDto(EmployeeEntity e, IReadOnlyCollection<long>? visibleCompanyIds)
    {
        List<AssignedCompanyInfo> assignedCompanies = e.EmployeeCompanies
            .Where(ec => ec.Company is not null
                         && ec.Company.IsActive
                         && (visibleCompanyIds is null || visibleCompanyIds.Contains(ec.CompanyId)))
            .Select(ec => new AssignedCompanyInfo(ec.CompanyId, ec.Company!.CompanyName))
            .DistinctBy(c => c.CompanyId)
            .OrderBy(c => c.CompanyName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        string companyNames = assignedCompanies.Count > 0
            ? string.Join(", ", assignedCompanies.Select(c => c.CompanyName))
            : "Unassigned";

        return new EmployeeDto(
            e.EmployeeId,
            assignedCompanies,
            companyNames,
            e.EmployeeCode,
            e.EmployeeName,
            e.EmployeeEmail,
            e.Status,
            e.Salary != null ? e.Salary.SalaryType : "DAILY",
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
            e.Role,
            e.Benefits != null && e.Benefits.HasWithholdingTax,
            e.Benefits != null ? e.Benefits.WithholdingTaxAmount : 0m,
            e.RestDays,
            e.ShiftId,
            e.AssignedShift?.ShiftName,
            null);
    }

    private static bool IsEmployeeCodeUniqueViolation(Exception ex)
    {
        PostgresException? pgEx = FindInnerException<PostgresException>(ex);
        if (pgEx is not null && pgEx.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            string hint = $"{pgEx.ConstraintName} {pgEx.ColumnName} {pgEx.Detail}".ToLowerInvariant();
            return hint.Contains("code");
        }

        return false;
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
