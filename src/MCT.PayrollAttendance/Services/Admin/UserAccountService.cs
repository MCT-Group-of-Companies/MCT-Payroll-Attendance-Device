using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Email;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Utils;

namespace MCT.PayrollAttendance.Services.Admin;

public sealed record UserAccountDto(
    long EmployeeId,
    string EmployeeCode,
    string FullName,
    string Email,
    string Role,
    string Status,
    IReadOnlyList<AssignedCompanyInfo> AssignedCompanies,
    DateTimeOffset? LastLoginAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool MustChangePassword = false,
    DateTimeOffset? TempPasswordExpiresAt = null,
    decimal BasicSalary = 0m,
    string SalaryType = "MONTHLY",
    string Shift = "MORNING",
    DateOnly DateHired = default,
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
    bool HasWithholdingTax = false,
    decimal WithholdingTaxAmount = 0m);

public sealed record CreateUserRequest(
    string? EmployeeCode,
    string FullName,
    string Email,
    string Role,
    IReadOnlyList<long> AssignedCompanyIds,
    bool IsActive = true,
    decimal BasicSalary = 0m,
    string Shift = "MORNING",
    DateOnly? DateHired = null,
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
    bool HasWithholdingTax = false,
    decimal WithholdingTaxAmount = 0m);

public sealed record UpdateUserRequest(
    string FullName,
    string Email,
    string Role,
    IReadOnlyList<long> AssignedCompanyIds,
    bool IsActive,
    string? EmployeeCode = null,
    decimal BasicSalary = 0m,
    string Shift = "MORNING",
    DateOnly? DateHired = null,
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
    bool HasWithholdingTax = false,
    decimal WithholdingTaxAmount = 0m);

public interface IUserAccountService
{
    Task<ServiceResult<IReadOnlyList<UserAccountDto>>> ListAsync(
        string? sessionToken,
        CancellationToken ct = default);

    Task<ServiceResult<UserAccountDto>> CreateAsync(
        string? sessionToken,
        CreateUserRequest request,
        CancellationToken ct = default);

    Task<ServiceResult<UserAccountDto>> UpdateAsync(
        string? sessionToken,
        long employeeId,
        UpdateUserRequest request,
        CancellationToken ct = default);

    Task<ServiceResult<UserAccountDto>> SetActiveAsync(
        string? sessionToken,
        long employeeId,
        bool isActive,
        CancellationToken ct = default);

    Task<ServiceResult<UserAccountDto>> ResendTemporaryCredentialsAsync(
        string? sessionToken,
        long employeeId,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> DeleteAsync(
        string? sessionToken,
        long employeeId,
        CancellationToken ct = default);
}

public sealed class UserAccountService : IUserAccountService
{
    public const string AuditModuleUser = "USER";

    private static readonly Regex EmailRegex = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

    private readonly IAuthorizationService _authorizationService;
    private readonly Func<PayrollDbContext> _contextFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ISupabaseAuthClient _supabaseAuthClient;
    private readonly Func<string?> _accessTokenProvider;
    private readonly IEmailService _emailService;
    private readonly ISecurePasswordGenerator _passwordGenerator;

    public UserAccountService(
        IAuthorizationService authorizationService,
        Func<PayrollDbContext>? contextFactory = null,
        TimeProvider? timeProvider = null,
        ISupabaseAuthClient? supabaseAuthClient = null,
        Func<string?>? accessTokenProvider = null,
        IEmailService? emailService = null,
        ISecurePasswordGenerator? passwordGenerator = null)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _contextFactory = contextFactory ?? DbContextFactory.Create;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _supabaseAuthClient = supabaseAuthClient ?? new SupabaseAuthClient();
        _accessTokenProvider = accessTokenProvider ?? (() => AppSession.SupabaseAccessToken);
        _emailService = emailService ?? new SupabaseEmailService();
        _passwordGenerator = passwordGenerator ?? new SecurePasswordGenerator();
    }

    public async Task<ServiceResult<IReadOnlyList<UserAccountDto>>> ListAsync(
        string? sessionToken,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageUsers,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<IReadOnlyList<UserAccountDto>>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        var users = await db.Employees
            .AsNoTracking()
            .Include(e => e.EmployeeCompanies)
                .ThenInclude(ec => ec.Company)
            .Include(e => e.Salary)
            .Include(e => e.Benefits)
            .Where(e => e.Role == AuthRepository.RoleAdmin || e.Role == AuthRepository.RoleSupervisor)
            .OrderBy(e => e.Role)
            .ThenBy(e => e.EmployeeName)
            .ToListAsync(ct);

        IReadOnlyList<UserAccountDto> result = users.Select(MapDto).ToList();
        return ServiceResult<IReadOnlyList<UserAccountDto>>.Ok(result, auth);
    }

    public async Task<ServiceResult<UserAccountDto>> CreateAsync(
        string? sessionToken,
        CreateUserRequest request,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageUsers,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<UserAccountDto>.FromAuthorizationFailure(auth);
        }

        string role = NormalizeLoginRole(request.Role);
        if (string.IsNullOrEmpty(role))
        {
            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Only ADMIN and SUPERVISOR accounts can be created. Regular EMPLOYEE records cannot have login accounts.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateOnly localToday = DateOnly.FromDateTime(now.LocalDateTime);

        if (!EmployeeValidator.TryValidateFields(
                request.EmployeeCode,
                requireEmployeeCode: false,
                request.FullName,
                request.Email,
                requireEmail: true,
                request.IsActive ? "ACTIVE" : "INACTIVE",
                allowResignedOrTerminated: false,
                request.Shift,
                "MONTHLY",
                request.BasicSalary,
                request.DateHired ?? localToday,
                request.WorkingDays,
                request.HasSss,
                request.SssAmount,
                request.HasPhilHealth,
                request.PhilHealthAmount,
                request.HasPagIbig,
                request.PagIbigAmount,
                request.HasCashBond,
                request.CashBondAmount,
                request.HasOthers,
                request.OthersAmount,
                request.HasWithholdingTax,
                request.WithholdingTaxAmount,
                localToday,
                out ValidatedEmployeeInput? validated,
                out string? validationError)
            || validated is null)
        {
            return ServiceResult<UserAccountDto>.Fail(ServiceErrorCode.ValidationError, validationError ?? "Invalid user account details.");
        }

        string fullName = validated.EmployeeName;
        string email = validated.Email!;

        if (request.IsActive && !_emailService.IsConfigured)
        {
            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Email delivery is not configured. Configure SUPABASE_FUNCTION_URL and SUPABASE_PUBLISHABLE_KEY before creating active accounts.");
        }

        await using var db = _contextFactory();

        bool emailExists = await db.Employees
            .AsNoTracking()
            .AnyAsync(e => e.EmployeeEmail != null
                           && e.EmployeeEmail.ToLower() == email, ct);

        if (emailExists)
        {
            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.Conflict,
                $"An account with email '{email}' already exists.");
        }

        bool autoGenerateCode = string.IsNullOrWhiteSpace(validated.EmployeeCode);
        string employeeCode = autoGenerateCode
            ? await GenerateNextUserCodeAsync(db, role, ct)
            : validated.EmployeeCode;

        if (!autoGenerateCode && await db.Employees.AsNoTracking().AnyAsync(e => e.EmployeeCode.ToLower() == employeeCode.ToLower(), ct))
        {
            return ServiceResult<UserAccountDto>.Fail(ServiceErrorCode.Conflict, $"Employee code '{employeeCode}' already exists.");
        }

        List<CompanyEntity> assignedActiveCompanies = new();
        if (request.AssignedCompanyIds is { Count: > 0 })
        {
            var requestedIds = request.AssignedCompanyIds.Where(id => id > 0).Distinct().ToList();
            if (requestedIds.Count > 0)
            {
                assignedActiveCompanies = await db.Companies
                    .AsNoTracking()
                    .Where(c => requestedIds.Contains(c.CompanyId) && c.IsActive)
                    .OrderBy(c => c.CompanyName)
                    .ToListAsync(ct);
            }
        }

        if (request.IsActive && assignedActiveCompanies.Count == 0)
        {
            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.ValidationError,
                $"An active {role} account must be assigned to at least one active company.");
        }

        long? auditCompanyId = assignedActiveCompanies.Count == 1
            ? assignedActiveCompanies[0].CompanyId
            : null;

        string status = assignedActiveCompanies.Count == 0
            ? "INACTIVE"
            : (request.IsActive ? "ACTIVE" : "INACTIVE");

        bool isActive = status == "ACTIVE";
        DateTimeOffset? tempPasswordExpiresAt = isActive ? now.AddHours(72) : null;
        string temporaryPassword = _passwordGenerator.Generate();

        string adminAccessToken = _accessTokenProvider() ?? string.Empty;
        ServiceResult<Guid> authCreate = await _supabaseAuthClient.CreateUserAsync(
            adminAccessToken,
            email,
            temporaryPassword,
            role,
            fullName,
            isActive,
            ct);

        if (!authCreate.IsSuccess)
        {
            return ServiceResult<UserAccountDto>.Fail(authCreate.ErrorCode, authCreate.Message);
        }

        Guid authUserId = authCreate.Data;

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            var entity = new EmployeeEntity
            {
                EmployeeCode = employeeCode,
                EmployeeName = fullName,
                EmployeeEmail = email,
                Status = status,
                Role = role,
                AuthUserId = authUserId,
                FailedLoginAttempts = 0,
                MustChangePassword = true,
                TempPasswordExpiresAt = tempPasswordExpiresAt,
                DateHired = validated.DateHired,
                Shift = validated.Shift,
                WorkingDays = validated.WorkingDays,
                CreatedAt = now,
                UpdatedAt = now
            };

            db.Employees.Add(entity);
            await db.SaveChangesAsync(ct);

            db.EmployeeSalaries.Add(new EmployeeSalaryEntity
            {
                EmployeeId = entity.EmployeeId,
                SalaryType = validated.SalaryType,
                BasicSalary = validated.BasicSalary,
                CreatedAt = now,
                UpdatedAt = now
            });

            db.EmployeeBenefits.Add(new EmployeeBenefitsEntity
            {
                EmployeeId = entity.EmployeeId,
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

            foreach (var company in assignedActiveCompanies)
            {
                db.EmployeeCompanies.Add(new EmployeeCompanyEntity
                {
                    EmployeeId = entity.EmployeeId,
                    CompanyId = company.CompanyId,
                    CreatedAt = now
                });
            }

            db.AuditLogs.Add(new AuditLogEntity
            {
                EmployeeId = auth.Actor.EmployeeId,
                CompanyId = auditCompanyId,
                Module = AuditModuleUser,
                Action = "CREATE",
                TableName = "employees",
                RecordId = entity.EmployeeId,
                OldValues = null,
                NewValues = JsonSerializer.Serialize(new
                {
                    employee_id = entity.EmployeeId,
                    employee_code = entity.EmployeeCode,
                    employee_name = entity.EmployeeName,
                    employee_email = entity.EmployeeEmail,
                    role = entity.Role,
                    status = entity.Status,
                    assigned_company_ids = assignedActiveCompanies.Select(c => c.CompanyId).ToArray(),
                    basic_salary = validated.BasicSalary,
                    shift = validated.Shift,
                    date_hired = validated.DateHired,
                    working_days = validated.WorkingDays
                }),
                CreatedAt = now
            });

            if (assignedActiveCompanies.Count > 0)
            {
                db.AuditLogs.Add(new AuditLogEntity
                {
                    EmployeeId = auth.Actor.EmployeeId,
                    CompanyId = auditCompanyId,
                    Module = AuditModuleUser,
                    Action = "UPDATE",
                    TableName = "employee_companies",
                    RecordId = entity.EmployeeId,
                    OldValues = JsonSerializer.Serialize(new { assigned_company_ids = Array.Empty<long>() }),
                    NewValues = JsonSerializer.Serialize(new
                    {
                        assigned_company_ids = assignedActiveCompanies.Select(c => c.CompanyId).ToArray()
                    }),
                    CreatedAt = now
                });
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            if (isActive && tempPasswordExpiresAt.HasValue)
            {
                EmailMessage welcomeEmail = WelcomeCredentialEmailBuilder.Build(
                    email,
                    fullName,
                    role,
                    temporaryPassword,
                    tempPasswordExpiresAt.Value,
                    isResend: false);

                ServiceResult<bool> emailResult = await _emailService.SendAsync(welcomeEmail, ct);
                if (!emailResult.IsSuccess)
                {
                    await RollbackCreatedUserAsync(
                        entity.EmployeeId,
                        authUserId,
                        auth.Actor.EmployeeId,
                        auditCompanyId,
                        adminAccessToken,
                        now);

                    return ServiceResult<UserAccountDto>.Fail(
                        ServiceErrorCode.Conflict,
                        $"Account creation was rolled back because sending the welcome email failed: {emailResult.Message}");
                }
            }

            return ServiceResult<UserAccountDto>.Ok(await LoadDtoAsync(db, entity.EmployeeId, ct), auth);
        }
        catch (Exception ex) when (ex is DbUpdateException or NpgsqlException or TimeoutException)
        {
            Trace.TraceError(
                $"UserAccountService.CreateAsync database write failed for role '{role}' and employee code '{employeeCode}': {ex}");

            bool authCleanupFailed = false;
            string? authCleanupError = null;
            try
            {
                ServiceResult<bool> deleteAuthResult = await _supabaseAuthClient.DeleteUserAsync(
                    adminAccessToken,
                    authUserId,
                    CancellationToken.None);

                if (!deleteAuthResult.IsSuccess)
                {
                    authCleanupFailed = true;
                    authCleanupError = deleteAuthResult.Message;
                }
            }
            catch (Exception cleanupEx)
            {
                authCleanupFailed = true;
                authCleanupError = cleanupEx.Message;
            }

            if (authCleanupFailed)
            {
                await TryLogAuthRollbackFailureAsync(
                    auth.Actor.EmployeeId,
                    auditCompanyId,
                    employeeId: null,
                    authUserId,
                    dbCleanupFailed: false,
                    dbError: null,
                    authCleanupFailed: true,
                    authError: authCleanupError,
                    now);
            }

            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.Conflict,
                MapCreateDatabaseErrorMessage(ex, email, employeeCode));
        }
        catch
        {
            try
            {
                await _supabaseAuthClient.DeleteUserAsync(adminAccessToken, authUserId, CancellationToken.None);
            }
            catch
            {
                // Best-effort cleanup of orphaned Supabase Auth user.
            }

            throw;
        }
    }

    public async Task<ServiceResult<UserAccountDto>> UpdateAsync(
        string? sessionToken,
        long employeeId,
        UpdateUserRequest request,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageUsers,
            targetRecordId: employeeId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<UserAccountDto>.FromAuthorizationFailure(auth);
        }

        string targetRole = NormalizeLoginRole(request.Role);
        if (string.IsNullOrEmpty(targetRole))
        {
            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Role must be ADMIN or SUPERVISOR.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateOnly localToday = DateOnly.FromDateTime(now.LocalDateTime);

        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        int activeAdminCount = await LockAndCountActiveAdminsAsync(db, ct);

        EmployeeEntity? entity = await db.Employees
            .Include(e => e.EmployeeCompanies)
                .ThenInclude(ec => ec.Company)
            .Include(e => e.Salary)
            .Include(e => e.Benefits)
            .FirstOrDefaultAsync(
                e => e.EmployeeId == employeeId
                     && (e.Role == AuthRepository.RoleAdmin || e.Role == AuthRepository.RoleSupervisor),
                ct);

        if (entity is null)
        {
            return ServiceResult<UserAccountDto>.Fail(ServiceErrorCode.NotFound, "User account was not found.");
        }

        string effectiveSalaryType = entity.Salary?.SalaryType ?? "MONTHLY";
        string rawEmployeeCode = string.IsNullOrWhiteSpace(request.EmployeeCode)
            ? entity.EmployeeCode
            : request.EmployeeCode;
        decimal rawBasicSalary = request.BasicSalary > 0m
            ? request.BasicSalary
            : (entity.Salary?.BasicSalary ?? 0m);

        if (!EmployeeValidator.TryValidateFields(
                rawEmployeeCode,
                requireEmployeeCode: true,
                request.FullName,
                request.Email,
                requireEmail: true,
                request.IsActive ? "ACTIVE" : "INACTIVE",
                allowResignedOrTerminated: false,
                request.Shift,
                effectiveSalaryType,
                rawBasicSalary,
                request.DateHired ?? entity.DateHired,
                request.WorkingDays,
                request.HasSss,
                request.SssAmount,
                request.HasPhilHealth,
                request.PhilHealthAmount,
                request.HasPagIbig,
                request.PagIbigAmount,
                request.HasCashBond,
                request.CashBondAmount,
                request.HasOthers,
                request.OthersAmount,
                request.HasWithholdingTax,
                request.WithholdingTaxAmount,
                localToday,
                out ValidatedEmployeeInput? validated,
                out string? validationError)
            || validated is null)
        {
            return ServiceResult<UserAccountDto>.Fail(ServiceErrorCode.ValidationError, validationError ?? "Invalid user account details.");
        }

        string fullName = validated.EmployeeName;
        string email = validated.Email!;
        string employeeCode = validated.EmployeeCode;

        bool duplicateCode = await db.Employees
            .AsNoTracking()
            .AnyAsync(e => e.EmployeeId != employeeId
                           && e.EmployeeCode.ToLower() == employeeCode.ToLower(), ct);

        if (duplicateCode)
        {
            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.Conflict,
                $"Employee code '{employeeCode}' already exists.");
        }

        bool duplicateEmail = await db.Employees
            .AsNoTracking()
            .AnyAsync(e => e.EmployeeId != employeeId
                           && e.EmployeeEmail != null
                           && e.EmployeeEmail.ToLower() == email, ct);

        if (duplicateEmail)
        {
            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.Conflict,
                $"Another account already uses email '{email}'.");
        }

        bool wasAdmin = string.Equals(entity.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase);
        bool wasActive = string.Equals(entity.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase);
        bool isSelf = entity.EmployeeId == auth.Actor.EmployeeId;
        bool demotingAdmin = wasAdmin && targetRole != AuthRepository.RoleAdmin;
        bool deactivatingAdmin = wasAdmin && wasActive && !request.IsActive;

        if (isSelf && (demotingAdmin || deactivatingAdmin))
        {
            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.ValidationError,
                "You cannot deactivate or demote your own System Administrator account.");
        }

        if (wasAdmin && wasActive && (demotingAdmin || deactivatingAdmin) && activeAdminCount <= 1)
        {
            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Cannot deactivate or demote the last remaining active System Administrator.");
        }

        string oldSnapshot = JsonSerializer.Serialize(new
        {
            employee_id = entity.EmployeeId,
            employee_code = entity.EmployeeCode,
            employee_name = entity.EmployeeName,
            employee_email = entity.EmployeeEmail,
            role = entity.Role,
            status = entity.Status,
            basic_salary = entity.Salary?.BasicSalary,
            shift = entity.Shift,
            date_hired = entity.DateHired,
            working_days = entity.WorkingDays
        });

        long[] oldCompanyIds = entity.EmployeeCompanies
            .Select(ec => ec.CompanyId)
            .OrderBy(id => id)
            .ToArray();

        List<CompanyEntity> newActiveCompanies = new();
        if (request.AssignedCompanyIds is { Count: > 0 })
        {
            var requestedIds = request.AssignedCompanyIds.Where(id => id > 0).Distinct().ToList();
            if (requestedIds.Count > 0)
            {
                newActiveCompanies = await db.Companies
                    .AsNoTracking()
                    .Where(c => requestedIds.Contains(c.CompanyId) && c.IsActive)
                    .OrderBy(c => c.CompanyName)
                    .ToListAsync(ct);
            }
        }

        long[] newCompanyIds = newActiveCompanies
            .Select(c => c.CompanyId)
            .OrderBy(id => id)
            .ToArray();

        if (request.IsActive && newActiveCompanies.Count == 0)
        {
            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.ValidationError,
                $"An active {targetRole} account must be assigned to at least one active company.");
        }

        string newStatus = newActiveCompanies.Count == 0
            ? "INACTIVE"
            : (request.IsActive ? "ACTIVE" : "INACTIVE");

        long? auditCompanyId = newCompanyIds.Length == 1 ? newCompanyIds[0] : null;

        bool identityOrStatusChanged =
            !string.Equals(entity.EmployeeEmail, email, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(entity.EmployeeName, fullName, StringComparison.Ordinal)
            || !string.Equals(entity.Role, targetRole, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(entity.Status, newStatus, StringComparison.OrdinalIgnoreCase);

        if (entity.AuthUserId.HasValue && identityOrStatusChanged)
        {
            ServiceResult<bool> authUpdate = await _supabaseAuthClient.UpdateUserAsync(
                _accessTokenProvider() ?? string.Empty,
                entity.AuthUserId.Value,
                email,
                null,
                targetRole,
                fullName,
                newStatus == "ACTIVE",
                ct);

            if (!authUpdate.IsSuccess)
            {
                return ServiceResult<UserAccountDto>.Fail(authUpdate.ErrorCode, authUpdate.Message);
            }
        }

        entity.EmployeeCode = employeeCode;
        entity.EmployeeName = fullName;
        entity.EmployeeEmail = email;
        entity.Role = targetRole;
        entity.Status = newStatus;
        entity.DateHired = validated.DateHired;
        entity.Shift = validated.Shift;
        entity.WorkingDays = validated.WorkingDays;
        entity.UpdatedAt = now;

        if (entity.Salary is null)
        {
            db.EmployeeSalaries.Add(new EmployeeSalaryEntity
            {
                EmployeeId = entity.EmployeeId,
                SalaryType = validated.SalaryType,
                BasicSalary = validated.BasicSalary,
                CreatedAt = now,
                UpdatedAt = now
            });
        }
        else
        {
            entity.Salary.BasicSalary = validated.BasicSalary;
            entity.Salary.UpdatedAt = now;
        }

        if (entity.Benefits is null)
        {
            db.EmployeeBenefits.Add(new EmployeeBenefitsEntity
            {
                EmployeeId = entity.EmployeeId,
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
            entity.Benefits.HasSss = validated.HasSss;
            entity.Benefits.SssAmount = validated.SssAmount;
            entity.Benefits.HasPhilHealth = validated.HasPhilHealth;
            entity.Benefits.PhilHealthAmount = validated.PhilHealthAmount;
            entity.Benefits.HasPagIbig = validated.HasPagIbig;
            entity.Benefits.PagIbigAmount = validated.PagIbigAmount;
            entity.Benefits.HasCashBond = validated.HasCashBond;
            entity.Benefits.CashBondAmount = validated.CashBondAmount;
            entity.Benefits.HasOthers = validated.HasOthers;
            entity.Benefits.OthersAmount = validated.OthersAmount;
            entity.Benefits.HasWithholdingTax = validated.HasWithholdingTax;
            entity.Benefits.WithholdingTaxAmount = validated.WithholdingTaxAmount;
            entity.Benefits.UpdatedAt = now;
        }

        // Sync employee_companies for both ADMIN and SUPERVISOR.
        bool assignmentsChanged = !oldCompanyIds.SequenceEqual(newCompanyIds);
        if (assignmentsChanged)
        {
            var existingLinks = entity.EmployeeCompanies.ToList();
            if (existingLinks.Count > 0)
            {
                db.EmployeeCompanies.RemoveRange(existingLinks);
            }

            foreach (var company in newActiveCompanies)
            {
                db.EmployeeCompanies.Add(new EmployeeCompanyEntity
                {
                    EmployeeId = entity.EmployeeId,
                    CompanyId = company.CompanyId,
                    CreatedAt = now
                });
            }
        }

        // Revoke active sessions on explicit deactivation, Admin -> Supervisor demotion, or 0 active companies.
        bool shouldRevokeSessions =
            newStatus != "ACTIVE"
            || demotingAdmin
            || newActiveCompanies.Count == 0;

        if (shouldRevokeSessions)
        {
            await RevokeActiveSessionsAsync(db, entity.EmployeeId, now, ct);
        }

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = auditCompanyId,
            Module = AuditModuleUser,
            Action = "UPDATE",
            TableName = "employees",
            RecordId = entity.EmployeeId,
            OldValues = oldSnapshot,
            NewValues = JsonSerializer.Serialize(new
            {
                employee_id = entity.EmployeeId,
                employee_code = entity.EmployeeCode,
                employee_name = entity.EmployeeName,
                employee_email = entity.EmployeeEmail,
                role = entity.Role,
                status = entity.Status,
                assigned_company_ids = newCompanyIds,
                basic_salary = validated.BasicSalary,
                shift = validated.Shift,
                date_hired = validated.DateHired,
                working_days = validated.WorkingDays
            }),
            CreatedAt = now
        });

        if (assignmentsChanged)
        {
            db.AuditLogs.Add(new AuditLogEntity
            {
                EmployeeId = auth.Actor.EmployeeId,
                CompanyId = auditCompanyId,
                Module = AuditModuleUser,
                Action = "UPDATE",
                TableName = "employee_companies",
                RecordId = entity.EmployeeId,
                OldValues = JsonSerializer.Serialize(new { assigned_company_ids = oldCompanyIds }),
                NewValues = JsonSerializer.Serialize(new { assigned_company_ids = newCompanyIds }),
                CreatedAt = now
            });
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<UserAccountDto>.Ok(await LoadDtoAsync(db, entity.EmployeeId, ct), auth);
    }

    public async Task<ServiceResult<UserAccountDto>> SetActiveAsync(
        string? sessionToken,
        long employeeId,
        bool isActive,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageUsers,
            targetRecordId: employeeId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<UserAccountDto>.FromAuthorizationFailure(auth);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        int activeAdminCount = await LockAndCountActiveAdminsAsync(db, ct);

        EmployeeEntity? entity = await db.Employees
            .Include(e => e.EmployeeCompanies)
                .ThenInclude(ec => ec.Company)
            .FirstOrDefaultAsync(
                e => e.EmployeeId == employeeId
                     && (e.Role == AuthRepository.RoleAdmin || e.Role == AuthRepository.RoleSupervisor),
                ct);

        if (entity is null)
        {
            return ServiceResult<UserAccountDto>.Fail(ServiceErrorCode.NotFound, "User account was not found.");
        }

        bool isAdmin = string.Equals(entity.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase);
        bool isSelf = entity.EmployeeId == auth.Actor.EmployeeId;

        if (!isActive && isAdmin && isSelf)
        {
            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.ValidationError,
                "You cannot deactivate your own System Administrator account.");
        }

        if (!isActive && isAdmin && string.Equals(entity.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase) && activeAdminCount <= 1)
        {
            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Cannot deactivate the last remaining active System Administrator.");
        }

        if (isActive && string.Equals(entity.Role, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase))
        {
            bool hasActiveCompany = entity.EmployeeCompanies.Any(ec => ec.Company is not null && ec.Company.IsActive);
            if (!hasActiveCompany)
            {
                return ServiceResult<UserAccountDto>.Fail(
                    ServiceErrorCode.ValidationError,
                    "Assign at least one active company before reactivating this Supervisor.");
            }
        }

        string oldStatus = entity.Status;
        string newStatus = isActive ? "ACTIVE" : "INACTIVE";

        if (entity.AuthUserId.HasValue && !string.Equals(oldStatus, newStatus, StringComparison.OrdinalIgnoreCase))
        {
            ServiceResult<bool> authUpdate = await _supabaseAuthClient.UpdateUserAsync(
                _accessTokenProvider() ?? string.Empty,
                entity.AuthUserId.Value,
                email: null,
                password: null,
                role: null,
                fullName: null,
                isActive: isActive,
                ct: ct);

            if (!authUpdate.IsSuccess)
            {
                return ServiceResult<UserAccountDto>.Fail(authUpdate.ErrorCode, authUpdate.Message);
            }
        }

        entity.Status = newStatus;
        entity.UpdatedAt = now;

        if (!isActive)
        {
            await RevokeActiveSessionsAsync(db, entity.EmployeeId, now, ct);
        }

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = entity.EmployeeCompanies.Count == 1 ? entity.EmployeeCompanies.First().CompanyId : null,
            Module = AuditModuleUser,
            Action = isActive ? "REACTIVATE" : "DEACTIVATE",
            TableName = "employees",
            RecordId = entity.EmployeeId,
            OldValues = JsonSerializer.Serialize(new { status = oldStatus }),
            NewValues = JsonSerializer.Serialize(new { status = entity.Status }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<UserAccountDto>.Ok(await LoadDtoAsync(db, entity.EmployeeId, ct), auth);
    }

    public async Task<ServiceResult<bool>> DeleteAsync(
        string? sessionToken,
        long employeeId,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageUsers,
            targetRecordId: employeeId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        int activeAdminCount = await LockAndCountActiveAdminsAsync(db, ct);

        EmployeeEntity? entity = await db.Employees
            .Include(e => e.EmployeeCompanies)
            .FirstOrDefaultAsync(
                e => e.EmployeeId == employeeId
                     && (e.Role == AuthRepository.RoleAdmin || e.Role == AuthRepository.RoleSupervisor),
                ct);

        if (entity is null)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.NotFound, "User account was not found.");
        }

        bool isAdmin = string.Equals(entity.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase);
        if (entity.EmployeeId == auth.Actor.EmployeeId)
        {
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.ValidationError,
                "You cannot delete your own System Administrator account.");
        }

        if (isAdmin && string.Equals(entity.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase) && activeAdminCount <= 1)
        {
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.ValidationError,
                "Cannot delete the last remaining active System Administrator.");
        }

        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlRawAsync("SET LOCAL app.allow_cascade_delete = 'on';", ct);
        }

        string oldSnapshot = JsonSerializer.Serialize(new
        {
            employee_id = entity.EmployeeId,
            employee_code = entity.EmployeeCode,
            employee_name = entity.EmployeeName,
            employee_email = entity.EmployeeEmail,
            role = entity.Role,
            status = entity.Status
        });

        long? companyId = entity.EmployeeCompanies.Count == 1 ? entity.EmployeeCompanies.First().CompanyId : null;
        Guid? authUserId = entity.AuthUserId;
        db.Employees.Remove(entity);
        await db.SaveChangesAsync(ct);

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = companyId,
            Module = AuditModuleUser,
            Action = "DELETE",
            TableName = "employees",
            RecordId = employeeId,
            OldValues = oldSnapshot,
            NewValues = null,
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);

        if (authUserId.HasValue)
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

    private static string NormalizeLoginRole(string? role)
    {
        if (string.Equals(role?.Trim(), AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase))
        {
            return AuthRepository.RoleAdmin;
        }

        if (string.Equals(role?.Trim(), AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase))
        {
            return AuthRepository.RoleSupervisor;
        }

        return string.Empty;
    }

    private static async Task<string> GenerateNextUserCodeAsync(PayrollDbContext db, string role, CancellationToken ct)
    {
        string prefix = role == AuthRepository.RoleAdmin ? "ADM-" : "SUP-";
        var existingCodes = await db.Employees
            .AsNoTracking()
            .Where(e => e.EmployeeCode.StartsWith(prefix))
            .Select(e => e.EmployeeCode)
            .ToListAsync(ct);

        int maxNumber = 0;
        foreach (string code in existingCodes)
        {
            if (code.Length > prefix.Length && int.TryParse(code[prefix.Length..], out int num) && num > maxNumber)
            {
                maxNumber = num;
            }
        }

        return $"{prefix}{maxNumber + 1:D3}";
    }

    private static async Task<int> LockAndCountActiveAdminsAsync(PayrollDbContext db, CancellationToken ct)
    {
        if (db.Database.IsNpgsql())
        {
            var ids = await db.Employees
                .FromSqlRaw("SELECT * FROM employees WHERE role = 'ADMIN' AND status = 'ACTIVE' FOR UPDATE")
                .Select(e => e.EmployeeId)
                .ToListAsync(ct);
            return ids.Count;
        }

        return await db.Employees
            .CountAsync(e => e.Role == AuthRepository.RoleAdmin && e.Status == "ACTIVE", ct);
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

        foreach (var session in openSessions)
        {
            session.RevokedAt = now;
        }
    }

    private static async Task<UserAccountDto> LoadDtoAsync(PayrollDbContext db, long employeeId, CancellationToken ct)
    {
        var entity = await db.Employees
            .AsNoTracking()
            .Include(e => e.EmployeeCompanies)
                .ThenInclude(ec => ec.Company)
            .Include(e => e.Salary)
            .Include(e => e.Benefits)
            .SingleAsync(e => e.EmployeeId == employeeId, ct);

        return MapDto(entity);
    }

    private static UserAccountDto MapDto(EmployeeEntity entity)
    {
        var assigned = entity.EmployeeCompanies
            .Where(ec => ec.Company is not null && ec.Company.IsActive)
            .Select(ec => new AssignedCompanyInfo(ec.CompanyId, ec.Company!.CompanyName))
            .DistinctBy(c => c.CompanyId)
            .OrderBy(c => c.CompanyName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new UserAccountDto(
            entity.EmployeeId,
            entity.EmployeeCode,
            entity.EmployeeName,
            entity.EmployeeEmail ?? string.Empty,
            entity.Role,
            entity.Status,
            assigned,
            entity.LastLoginAt,
            entity.CreatedAt,
            entity.UpdatedAt,
            entity.MustChangePassword,
            entity.TempPasswordExpiresAt,
            entity.Salary?.BasicSalary ?? 0m,
            entity.Salary?.SalaryType ?? "MONTHLY",
            entity.Shift,
            entity.DateHired,
            entity.WorkingDays,
            entity.Benefits?.HasSss ?? false,
            entity.Benefits?.SssAmount ?? 0m,
            entity.Benefits?.HasPhilHealth ?? false,
            entity.Benefits?.PhilHealthAmount ?? 0m,
            entity.Benefits?.HasPagIbig ?? false,
            entity.Benefits?.PagIbigAmount ?? 0m,
            entity.Benefits?.HasCashBond ?? false,
            entity.Benefits?.CashBondAmount ?? 0m,
            entity.Benefits?.HasOthers ?? false,
            entity.Benefits?.OthersAmount ?? 0m,
            entity.Benefits?.HasWithholdingTax ?? false,
            entity.Benefits?.WithholdingTaxAmount ?? 0m);
    }

    public async Task<ServiceResult<UserAccountDto>> ResendTemporaryCredentialsAsync(
        string? sessionToken,
        long employeeId,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageUsers,
            targetRecordId: employeeId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<UserAccountDto>.FromAuthorizationFailure(auth);
        }

        if (!_emailService.IsConfigured)
        {
            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Email delivery is not configured. Configure SUPABASE_FUNCTION_URL and SUPABASE_PUBLISHABLE_KEY before resending credentials.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        EmployeeEntity? entity;
        if (db.Database.IsNpgsql())
        {
            entity = await db.Employees
                .FromSqlRaw("SELECT * FROM employees WHERE employee_id = {0} FOR UPDATE", employeeId)
                .FirstOrDefaultAsync(ct);
        }
        else
        {
            entity = await db.Employees
                .FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);
        }

        if (entity is null || (entity.Role != AuthRepository.RoleAdmin && entity.Role != AuthRepository.RoleSupervisor))
        {
            return ServiceResult<UserAccountDto>.Fail(ServiceErrorCode.NotFound, "User account was not found.");
        }

        if (!string.Equals(entity.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
        {
            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Temporary credentials can only be resent to ACTIVE user accounts.");
        }

        if (!entity.MustChangePassword)
        {
            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.ValidationError,
                "This user has already completed first-login password setup. Use Forgot Password to reset.");
        }

        if (!entity.AuthUserId.HasValue)
        {
            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.Conflict,
                "User account is not linked to a Supabase Auth identity.");
        }

        if (string.IsNullOrWhiteSpace(entity.EmployeeEmail))
        {
            return ServiceResult<UserAccountDto>.Fail(
                ServiceErrorCode.ValidationError,
                "User account does not have an email address.");
        }

        string temporaryPassword = _passwordGenerator.Generate();
        DateTimeOffset expiresAt = now.AddHours(72);

        ServiceResult<bool> authUpdate = await _supabaseAuthClient.UpdateUserAsync(
            _accessTokenProvider() ?? string.Empty,
            entity.AuthUserId.Value,
            entity.EmployeeEmail,
            temporaryPassword,
            entity.Role,
            entity.EmployeeName,
            true,
            ct);

        if (!authUpdate.IsSuccess)
        {
            return ServiceResult<UserAccountDto>.Fail(authUpdate.ErrorCode, authUpdate.Message);
        }

        entity.TempPasswordExpiresAt = expiresAt;
        entity.FailedLoginAttempts = 0;
        entity.LockedUntil = null;
        entity.UpdatedAt = now;

        await RevokeActiveSessionsAsync(db, entity.EmployeeId, now, ct);

        EmailMessage emailMessage = WelcomeCredentialEmailBuilder.Build(
            entity.EmployeeEmail,
            entity.EmployeeName,
            entity.Role,
            temporaryPassword,
            expiresAt,
            isResend: true);

        ServiceResult<bool> emailResult = await _emailService.SendAsync(emailMessage, ct);
        if (!emailResult.IsSuccess)
        {
            await tx.RollbackAsync(ct);
            return ServiceResult<UserAccountDto>.Fail(emailResult.ErrorCode, emailResult.Message);
        }

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = null,
            Module = AuditModuleUser,
            Action = "USER_RESEND_CREDENTIALS",
            TableName = "employees",
            RecordId = entity.EmployeeId,
            OldValues = null,
            NewValues = JsonSerializer.Serialize(new
            {
                employee_id = entity.EmployeeId,
                employee_email = entity.EmployeeEmail,
                temp_password_expires_at = expiresAt
            }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<UserAccountDto>.Ok(await LoadDtoAsync(db, entity.EmployeeId, ct), auth);
    }

    private async Task RollbackCreatedUserAsync(
        long employeeId,
        Guid authUserId,
        long actorEmployeeId,
        long? companyId,
        string adminAccessToken,
        DateTimeOffset now)
    {
        bool dbCleanupFailed = false;
        bool authCleanupFailed = false;
        string? dbError = null;
        string? authError = null;

        try
        {
            await using var cleanupDb = _contextFactory();
            await using var cleanupTx = await cleanupDb.Database.BeginTransactionAsync(CancellationToken.None);
            if (cleanupDb.Database.IsNpgsql())
            {
                await cleanupDb.Database.ExecuteSqlRawAsync(
                    "SET LOCAL app.allow_cascade_delete = 'on';",
                    CancellationToken.None);
            }

            EmployeeEntity? createdRow = await cleanupDb.Employees
                .Include(e => e.EmployeeCompanies)
                .FirstOrDefaultAsync(e => e.EmployeeId == employeeId, CancellationToken.None);

            if (createdRow is not null)
            {
                if (createdRow.EmployeeCompanies.Count > 0)
                {
                    cleanupDb.EmployeeCompanies.RemoveRange(createdRow.EmployeeCompanies);
                }

                cleanupDb.Employees.Remove(createdRow);
                await cleanupDb.SaveChangesAsync(CancellationToken.None);
            }

            await cleanupTx.CommitAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            dbCleanupFailed = true;
            dbError = ex.Message;
        }

        try
        {
            ServiceResult<bool> deleteAuthResult = await _supabaseAuthClient.DeleteUserAsync(
                adminAccessToken,
                authUserId,
                CancellationToken.None);

            if (!deleteAuthResult.IsSuccess)
            {
                authCleanupFailed = true;
                authError = deleteAuthResult.Message;
            }
        }
        catch (Exception ex)
        {
            authCleanupFailed = true;
            authError = ex.Message;
        }

        if (dbCleanupFailed || authCleanupFailed)
        {
            await TryLogAuthRollbackFailureAsync(
                actorEmployeeId,
                companyId,
                employeeId,
                authUserId,
                dbCleanupFailed,
                dbError,
                authCleanupFailed,
                authError,
                now);
        }
    }

    private async Task TryLogAuthRollbackFailureAsync(
        long actorEmployeeId,
        long? companyId,
        long? employeeId,
        Guid authUserId,
        bool dbCleanupFailed,
        string? dbError,
        bool authCleanupFailed,
        string? authError,
        DateTimeOffset now)
    {
        try
        {
            await using var auditDb = _contextFactory();
            auditDb.AuditLogs.Add(new AuditLogEntity
            {
                EmployeeId = actorEmployeeId,
                CompanyId = companyId,
                Module = AuditModuleUser,
                Action = "AUTH_ROLLBACK_FAILED",
                TableName = "employees",
                RecordId = employeeId,
                OldValues = null,
                NewValues = JsonSerializer.Serialize(new
                {
                    employee_id = employeeId,
                    auth_user_id = authUserId,
                    db_cleanup_failed = dbCleanupFailed,
                    db_error = dbError,
                    auth_cleanup_failed = authCleanupFailed,
                    auth_error = authError
                }),
                CreatedAt = now
            });

            await auditDb.SaveChangesAsync(CancellationToken.None);
        }
        catch
        {
            // Best-effort audit logging when rollback fails.
        }
    }

    private static string MapCreateDatabaseErrorMessage(Exception ex, string email, string employeeCode)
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
                        return $"An account with email '{email}' already exists.";
                    }

                    if (hint.Contains("code"))
                    {
                        return $"Employee code '{employeeCode}' already exists.";
                    }

                    return "A user account with the same email or employee code already exists.";
                }
                case PostgresErrorCodes.UndefinedColumn:
                case PostgresErrorCodes.UndefinedTable:
                    return "The database schema is missing a required user account update. Apply the latest database migration and try again.";
                case PostgresErrorCodes.ForeignKeyViolation:
                    return "One or more selected companies are no longer available. Refresh the list and try again.";
            }
        }

        if (ex is TimeoutException || FindInnerException<TimeoutException>(ex) is not null
            || ex is NpgsqlException || FindInnerException<NpgsqlException>(ex) is not null)
        {
            return "Unable to save the user account due to a database connection or timeout issue. Please try again.";
        }

        return "Unable to save the user account to the database. Please try again.";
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
}
