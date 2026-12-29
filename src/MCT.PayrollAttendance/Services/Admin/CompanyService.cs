using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Services.Admin;

public sealed record CompanyDto(
    long CompanyId,
    string CompanyName,
    bool IsActive,
    int ActiveEmployeeCount,
    int AssignedSupervisorCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record DeleteCompanyResult(
    long CompanyId,
    string CompanyName,
    int InactivatedEmployeesCount,
    int InactivatedSupervisorsCount);

public interface ICompanyService
{
    Task<ServiceResult<IReadOnlyList<CompanyDto>>> ListAsync(
        string? sessionToken,
        bool includeInactive = true,
        CancellationToken ct = default);

    Task<ServiceResult<CompanyDto>> CreateAsync(
        string? sessionToken,
        string companyName,
        bool isActive = true,
        CancellationToken ct = default);

    Task<ServiceResult<CompanyDto>> UpdateAsync(
        string? sessionToken,
        long companyId,
        string companyName,
        CancellationToken ct = default);

    Task<ServiceResult<CompanyDto>> SetActiveAsync(
        string? sessionToken,
        long companyId,
        bool isActive,
        CancellationToken ct = default);

    Task<ServiceResult<DeleteCompanyResult>> DeleteAsync(
        string? sessionToken,
        long companyId,
        CancellationToken ct = default);
}

public sealed class CompanyService : ICompanyService
{
    public const string AuditModuleCompany = "COMPANY";

    private readonly IAuthorizationService _authorizationService;
    private readonly Func<PayrollDbContext> _contextFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ICompanyRepository _companyRepository;
    private readonly ISupabaseAuthClient? _supabaseAuthClient;
    private readonly Func<string?> _accessTokenProvider;

    public CompanyService(
        IAuthorizationService authorizationService,
        Func<PayrollDbContext>? contextFactory = null,
        TimeProvider? timeProvider = null,
        ICompanyRepository? companyRepository = null,
        ISupabaseAuthClient? supabaseAuthClient = null,
        Func<string?>? accessTokenProvider = null)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _contextFactory = contextFactory ?? DbContextFactory.Create;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _companyRepository = companyRepository ?? new CompanyRepository(_contextFactory);
        _supabaseAuthClient = supabaseAuthClient;
        _accessTokenProvider = accessTokenProvider ?? (() => AppSession.SupabaseAccessToken);
    }

    public async Task<ServiceResult<IReadOnlyList<CompanyDto>>> ListAsync(
        string? sessionToken,
        bool includeInactive = true,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageCompanies,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<IReadOnlyList<CompanyDto>>.FromAuthorizationFailure(auth);
        }

        IReadOnlyList<CompanyDto> companies = await _companyRepository.ListAsync(includeInactive, ct);
        return ServiceResult<IReadOnlyList<CompanyDto>>.Ok(companies, auth);
    }

    public async Task<ServiceResult<CompanyDto>> CreateAsync(
        string? sessionToken,
        string companyName,
        bool isActive = true,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageCompanies,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<CompanyDto>.FromAuthorizationFailure(auth);
        }

        if (!CompanyValidator.TryValidateCompanyName(companyName, out string normalized, out string? nameError))
        {
            return ServiceResult<CompanyDto>.Fail(ServiceErrorCode.ValidationError, nameError!);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        bool duplicate = await _companyRepository.ExistsByNameAsync(db, normalized, excludeCompanyId: null, ct);
        if (duplicate)
        {
            return ServiceResult<CompanyDto>.Fail(
                ServiceErrorCode.Conflict,
                $"A company named '{normalized}' already exists.");
        }

        var entity = new CompanyEntity
        {
            CompanyName = normalized,
            IsActive = isActive,
            CreatedAt = now,
            UpdatedAt = now,
            Shifts = [ShiftEntity.First(now)]
        };

        try
        {
            _companyRepository.Add(db, entity);
            await db.SaveChangesAsync(ct);

            _companyRepository.AddAuditLog(db, new AuditLogEntity
            {
                EmployeeId = auth.Actor.EmployeeId,
                CompanyId = entity.CompanyId,
                Module = AuditModuleCompany,
                Action = "CREATE",
                TableName = "companies",
                RecordId = entity.CompanyId,
                OldValues = null,
                NewValues = JsonSerializer.Serialize(new
                {
                    company_id = entity.CompanyId,
                    company_name = entity.CompanyName,
                    is_active = entity.IsActive
                }),
                CreatedAt = now
            });

            await db.SaveChangesAsync(ct);
            CompanyDto dto = await _companyRepository.BuildDtoAsync(db, entity.CompanyId, ct);
            await tx.CommitAsync(ct);

            return ServiceResult<CompanyDto>.Ok(dto, auth);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            await tx.RollbackAsync(ct);
            return ServiceResult<CompanyDto>.Fail(
                ServiceErrorCode.Conflict,
                $"A company named '{normalized}' already exists.");
        }
    }

    public async Task<ServiceResult<CompanyDto>> UpdateAsync(
        string? sessionToken,
        long companyId,
        string companyName,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageCompanies,
            targetCompanyId: companyId,
            targetRecordId: companyId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<CompanyDto>.FromAuthorizationFailure(auth);
        }

        if (!CompanyValidator.TryValidateCompanyId(companyId, out string? idError))
        {
            return ServiceResult<CompanyDto>.Fail(ServiceErrorCode.ValidationError, idError!);
        }

        if (!CompanyValidator.TryValidateCompanyName(companyName, out string normalized, out string? nameError))
        {
            return ServiceResult<CompanyDto>.Fail(ServiceErrorCode.ValidationError, nameError!);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        CompanyEntity? entity = await _companyRepository.GetByIdForUpdateAsync(db, companyId, ct);
        if (entity is null)
        {
            return ServiceResult<CompanyDto>.Fail(ServiceErrorCode.NotFound, "Company was not found.");
        }

        if (string.Equals(entity.CompanyName, normalized, StringComparison.Ordinal))
        {
            CompanyDto unchangedDto = await _companyRepository.BuildDtoAsync(db, entity.CompanyId, ct);
            await tx.CommitAsync(ct);
            return ServiceResult<CompanyDto>.Ok(unchangedDto, auth);
        }

        bool duplicate = await _companyRepository.ExistsByNameAsync(db, normalized, excludeCompanyId: companyId, ct);
        if (duplicate)
        {
            return ServiceResult<CompanyDto>.Fail(
                ServiceErrorCode.Conflict,
                $"A company named '{normalized}' already exists.");
        }

        string oldSnapshot = JsonSerializer.Serialize(new
        {
            company_id = entity.CompanyId,
            company_name = entity.CompanyName,
            is_active = entity.IsActive
        });

        try
        {
            entity.CompanyName = normalized;
            entity.UpdatedAt = now;

            _companyRepository.AddAuditLog(db, new AuditLogEntity
            {
                EmployeeId = auth.Actor.EmployeeId,
                CompanyId = entity.CompanyId,
                Module = AuditModuleCompany,
                Action = "UPDATE",
                TableName = "companies",
                RecordId = entity.CompanyId,
                OldValues = oldSnapshot,
                NewValues = JsonSerializer.Serialize(new
                {
                    company_id = entity.CompanyId,
                    company_name = entity.CompanyName,
                    is_active = entity.IsActive
                }),
                CreatedAt = now
            });

            await db.SaveChangesAsync(ct);
            CompanyDto dto = await _companyRepository.BuildDtoAsync(db, entity.CompanyId, ct);
            await tx.CommitAsync(ct);

            return ServiceResult<CompanyDto>.Ok(dto, auth);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            await tx.RollbackAsync(ct);
            return ServiceResult<CompanyDto>.Fail(
                ServiceErrorCode.Conflict,
                $"A company named '{normalized}' already exists.");
        }
    }

    public Task<ServiceResult<CompanyDto>> SetActiveAsync(
        string? sessionToken,
        long companyId,
        bool isActive,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => SetActiveCoreAsync(sessionToken, companyId, isActive, ct));

    private async Task<ServiceResult<CompanyDto>> SetActiveCoreAsync(
        string? sessionToken,
        long companyId,
        bool isActive,
        CancellationToken ct)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageCompanies,
            targetCompanyId: companyId,
            targetRecordId: companyId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<CompanyDto>.FromAuthorizationFailure(auth);
        }

        if (!CompanyValidator.TryValidateCompanyId(companyId, out string? idError))
        {
            return ServiceResult<CompanyDto>.Fail(ServiceErrorCode.ValidationError, idError!);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        CompanyEntity? entity = await _companyRepository.GetByIdForUpdateAsync(db, companyId, ct);
        if (entity is null)
        {
            return ServiceResult<CompanyDto>.Fail(ServiceErrorCode.NotFound, "Company was not found.");
        }

        if (entity.IsActive == isActive)
        {
            CompanyDto unchangedDto = await _companyRepository.BuildDtoAsync(db, entity.CompanyId, ct);
            await tx.CommitAsync(ct);
            return ServiceResult<CompanyDto>.Ok(unchangedDto, auth);
        }

        string oldSnapshot = JsonSerializer.Serialize(new
        {
            company_id = entity.CompanyId,
            company_name = entity.CompanyName,
            is_active = entity.IsActive
        });

        List<Guid> inactivatedAdminAuthIds = [];
        if (!isActive)
        {
            var adminCheckError = await ValidateAndInactivateAdminsAsync(
                db,
                companyId,
                entity.CompanyName,
                auth.Actor.EmployeeId,
                clearCompanyIdOnAudit: false,
                reason: "company_deactivated",
                now,
                inactivatedAdminAuthIds,
                ct);
            if (adminCheckError is not null)
            {
                await tx.RollbackAsync(ct);
                return ServiceResult<CompanyDto>.Fail(ServiceErrorCode.ValidationError, adminCheckError);
            }
        }

        entity.IsActive = isActive;
        entity.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        // Contributions follow each employee to a company that is still open. Reopening one enrolls nobody again.
        List<long> linkedEmployeeIds = await LinkedEmployeeIdsAsync(db, companyId, ct);
        var moves = await DeductionCompanyRules.ApplyAsync(db, linkedEmployeeIds, auth.Actor.EmployeeId, now, ct);
        await db.SaveChangesAsync(ct);

        int inactivatedEmployees = 0;
        int inactivatedSupervisors = 0;

        if (!isActive)
        {
            inactivatedEmployees = await _companyRepository.InactivateEmployeesAsync(
                db,
                companyId,
                clearCompanyId: false,
                now,
                actorEmployeeId: auth.Actor.EmployeeId,
                companyName: entity.CompanyName,
                reason: "company_deactivated",
                ct: ct);

            inactivatedSupervisors = await _companyRepository.ReassignOrInactivateSupervisorsAsync(
                db,
                companyId,
                candidateSupervisorIds: null,
                clearCompanyIdOnInactivate: false,
                now,
                actorEmployeeId: auth.Actor.EmployeeId,
                lostCompanyName: entity.CompanyName,
                reason: "company_deactivated",
                ct: ct);
        }

        _companyRepository.AddAuditLog(db, new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = entity.CompanyId,
            Module = AuditModuleCompany,
            Action = isActive ? "REACTIVATE" : "DEACTIVATE",
            TableName = "companies",
            RecordId = entity.CompanyId,
            OldValues = oldSnapshot,
            NewValues = JsonSerializer.Serialize(new
            {
                company_id = entity.CompanyId,
                company_name = entity.CompanyName,
                is_active = entity.IsActive,
                inactivated_employees = inactivatedEmployees,
                inactivated_supervisors = inactivatedSupervisors,
                employees_with_moved_contributions = moves.Select(m => m.EmployeeId).Distinct().Count()
            }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        CompanyDto dto = await _companyRepository.BuildDtoAsync(db, entity.CompanyId, ct);
        await tx.CommitAsync(ct);

        await SyncInactivatedAdminAuthAsync(inactivatedAdminAuthIds, ct);

        return ServiceResult<CompanyDto>.Ok(dto, auth);
    }

    public Task<ServiceResult<DeleteCompanyResult>> DeleteAsync(
        string? sessionToken,
        long companyId,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => DeleteCoreAsync(sessionToken, companyId, ct));

    private async Task<ServiceResult<DeleteCompanyResult>> DeleteCoreAsync(
        string? sessionToken,
        long companyId,
        CancellationToken ct)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageCompanies,
            targetCompanyId: companyId,
            targetRecordId: companyId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<DeleteCompanyResult>.FromAuthorizationFailure(auth);
        }

        if (!CompanyValidator.TryValidateCompanyId(companyId, out string? idError))
        {
            return ServiceResult<DeleteCompanyResult>.Fail(ServiceErrorCode.ValidationError, idError!);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        CompanyEntity? entity = await _companyRepository.GetByIdForUpdateAsync(db, companyId, ct);
        if (entity is null)
        {
            return ServiceResult<DeleteCompanyResult>.Fail(ServiceErrorCode.NotFound, "Company was not found.");
        }

        if (await ReleasedPay.IsPaidByAsync(db, companyId, ct))
        {
            return ServiceResult<DeleteCompanyResult>.Fail(ServiceErrorCode.Conflict, ReleasedPay.CompanyMessage);
        }

        string companyName = entity.CompanyName;
        string oldSnapshot = JsonSerializer.Serialize(new
        {
            company_id = entity.CompanyId,
            company_name = entity.CompanyName,
            is_active = entity.IsActive
        });

        List<Guid> inactivatedAdminAuthIds = [];
        var adminCheckError = await ValidateAndInactivateAdminsAsync(
            db,
            companyId,
            companyName,
            auth.Actor.EmployeeId,
            clearCompanyIdOnAudit: true,
            reason: "company_deleted",
            now,
            inactivatedAdminAuthIds,
            ct);
        if (adminCheckError is not null)
        {
            await tx.RollbackAsync(ct);
            return ServiceResult<DeleteCompanyResult>.Fail(ServiceErrorCode.ValidationError, adminCheckError);
        }

        await _companyRepository.EnableCascadeDeleteAsync(db, ct);

        // Identify affected employees and supervisors before cascading deletes remove employee_companies / null out company_id.
        List<long> affectedEmployeeIds = await _companyRepository.GetActiveEmployeeIdsAsync(db, companyId, ct);
        List<long> affectedSupervisorIds = await _companyRepository.GetActiveSupervisorIdsForCompanyAsync(db, companyId, ct);

        // Before the settings are deleted with the company, its contributions move to one the employee still works in.
        await DeductionCompanyRules.ApplyAsync(
            db, await LinkedEmployeeIdsAsync(db, companyId, ct), auth.Actor.EmployeeId, now, ct, closingCompanyId: companyId);
        await db.SaveChangesAsync(ct);

        await _companyRepository.DeleteOwnedPayrollDataAsync(db, companyId, ct);
        _companyRepository.Remove(db, entity);
        await db.SaveChangesAsync(ct);

        int inactivatedEmployees = await _companyRepository.InactivateEmployeesByIdsAsync(
            db,
            affectedEmployeeIds,
            clearCompanyId: true,
            now,
            actorEmployeeId: auth.Actor.EmployeeId,
            sourceCompanyId: companyId,
            sourceCompanyName: companyName,
            reason: "company_deleted",
            ct: ct);

        int inactivatedSupervisors = await _companyRepository.ReassignOrInactivateSupervisorsAsync(
            db,
            companyId,
            affectedSupervisorIds,
            clearCompanyIdOnInactivate: true,
            now,
            actorEmployeeId: auth.Actor.EmployeeId,
            lostCompanyName: companyName,
            reason: "company_deleted",
            ct: ct);

        _companyRepository.AddAuditLog(db, new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = null,
            Module = AuditModuleCompany,
            Action = "DELETE",
            TableName = "companies",
            RecordId = companyId,
            OldValues = oldSnapshot,
            NewValues = JsonSerializer.Serialize(new
            {
                inactivated_employees = inactivatedEmployees,
                inactivated_supervisors = inactivatedSupervisors
            }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await SyncInactivatedAdminAuthAsync(inactivatedAdminAuthIds, ct);

        return ServiceResult<DeleteCompanyResult>.Ok(
            new DeleteCompanyResult(companyId, companyName, inactivatedEmployees, inactivatedSupervisors),
            auth);
    }

    private static Task<List<long>> LinkedEmployeeIdsAsync(PayrollDbContext db, long companyId, CancellationToken ct) =>
        db.EmployeeCompanies
            .Where(ec => ec.CompanyId == companyId && ec.Employee.Role == AuthRepository.RoleEmployee)
            .Select(ec => ec.EmployeeId)
            .ToListAsync(ct);

    private async Task<string?> ValidateAndInactivateAdminsAsync(
        PayrollDbContext db,
        long targetCompanyId,
        string targetCompanyName,
        long actorEmployeeId,
        bool clearCompanyIdOnAudit,
        string reason,
        DateTimeOffset now,
        List<Guid> inactivatedAdminAuthIds,
        CancellationToken ct)
    {
        List<EmployeeEntity> activeAdmins = await _companyRepository.GetActiveAdminsForUpdateAsync(db, ct);
        if (activeAdmins.Count == 0)
        {
            return null;
        }

        EmployeeEntity? actingAdmin = activeAdmins.FirstOrDefault(a => a.EmployeeId == actorEmployeeId);
        if (actingAdmin is not null && actingAdmin.EmployeeCompanies.Count > 0)
        {
            int actorRemaining = actingAdmin.EmployeeCompanies
                .Count(ec => ec.Company is not null && ec.Company.IsActive && ec.CompanyId != targetCompanyId);
            if (actorRemaining == 0)
            {
                return "You cannot deactivate or delete this company because it would leave your Administrator account with no active companies.";
            }
        }

        var adminsWithLinks = activeAdmins.Where(a => a.EmployeeCompanies.Count > 0).ToList();
        if (adminsWithLinks.Count > 0)
        {
            int remainingActiveAdmins = adminsWithLinks.Count(a =>
                a.EmployeeCompanies.Any(ec => ec.Company is not null && ec.Company.IsActive && ec.CompanyId != targetCompanyId));

            if (remainingActiveAdmins == 0)
            {
                return "Cannot deactivate or delete this company because it would leave the last active Administrator with no active companies.";
            }
        }

        foreach (var admin in adminsWithLinks)
        {
            if (admin.EmployeeId == actorEmployeeId)
            {
                continue;
            }

            bool losesLastCompany = admin.EmployeeCompanies.Any(ec => ec.CompanyId == targetCompanyId)
                && !admin.EmployeeCompanies.Any(ec => ec.Company is not null && ec.Company.IsActive && ec.CompanyId != targetCompanyId);

            if (!losesLastCompany)
            {
                continue;
            }

            string oldStatus = admin.Status;
            admin.Status = "INACTIVE";
            admin.UpdatedAt = now;

            var openSessions = await db.AuthSessions
                .Where(s => s.EmployeeId == admin.EmployeeId && s.RevokedAt == null)
                .ToListAsync(ct);

            foreach (var session in openSessions)
            {
                session.RevokedAt = now;
            }

            if (admin.AuthUserId.HasValue)
            {
                inactivatedAdminAuthIds.Add(admin.AuthUserId.Value);
            }

            _companyRepository.AddAuditLog(db, new AuditLogEntity
            {
                EmployeeId = actorEmployeeId,
                CompanyId = clearCompanyIdOnAudit ? null : targetCompanyId,
                Module = "USER",
                Action = "DEACTIVATE",
                TableName = "employees",
                RecordId = admin.EmployeeId,
                OldValues = JsonSerializer.Serialize(new { status = oldStatus }),
                NewValues = JsonSerializer.Serialize(new
                {
                    status = admin.Status,
                    reason,
                    source_company_id = targetCompanyId,
                    source_company_name = targetCompanyName
                }),
                CreatedAt = now
            });
        }

        return null;
    }

    private async Task SyncInactivatedAdminAuthAsync(List<Guid> authUserIds, CancellationToken ct)
    {
        if (_supabaseAuthClient is null || authUserIds.Count == 0)
        {
            return;
        }

        string token = _accessTokenProvider() ?? string.Empty;
        foreach (Guid authUserId in authUserIds)
        {
            await _supabaseAuthClient.UpdateUserAsync(
                token,
                authUserId,
                email: null,
                password: null,
                role: null,
                fullName: null,
                isActive: false,
                ct: ct);
        }
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        return ex.InnerException is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation;
    }
}
