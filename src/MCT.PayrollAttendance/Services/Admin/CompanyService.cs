using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Auth;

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

    public CompanyService(
        IAuthorizationService authorizationService,
        Func<PayrollDbContext>? contextFactory = null,
        TimeProvider? timeProvider = null)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _contextFactory = contextFactory ?? DbContextFactory.Create;
        _timeProvider = timeProvider ?? TimeProvider.System;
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

        await using var db = _contextFactory();
        IQueryable<CompanyEntity> query = db.Companies.AsNoTracking();
        if (!includeInactive)
        {
            query = query.Where(c => c.IsActive);
        }

        var companies = await query
            .OrderBy(c => c.CompanyName)
            .Select(c => new CompanyDto(
                c.CompanyId,
                c.CompanyName,
                c.IsActive,
                c.Employees.Count(e => e.Role == AuthRepository.RoleEmployee && e.Status == "ACTIVE"),
                c.EmployeeCompanies.Count(ec => ec.Employee.Role == AuthRepository.RoleSupervisor && ec.Employee.Status == "ACTIVE"),
                c.CreatedAt,
                c.UpdatedAt))
            .ToListAsync(ct);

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

        string normalized = (companyName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > 50)
        {
            return ServiceResult<CompanyDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Company name is required and must be 50 characters or fewer.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();

        bool duplicate = await db.Companies
            .AsNoTracking()
            .AnyAsync(c => c.CompanyName.ToLower() == normalized.ToLower(), ct);

        if (duplicate)
        {
            return ServiceResult<CompanyDto>.Fail(
                ServiceErrorCode.Conflict,
                $"A company named '{normalized}' already exists.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var entity = new CompanyEntity
        {
            CompanyName = normalized,
            IsActive = isActive,
            CreatedAt = now,
            UpdatedAt = now
        };

        db.Companies.Add(entity);
        await db.SaveChangesAsync(ct);

        db.AuditLogs.Add(new AuditLogEntity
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
        await tx.CommitAsync(ct);

        return ServiceResult<CompanyDto>.Ok(
            new CompanyDto(entity.CompanyId, entity.CompanyName, entity.IsActive, 0, 0, entity.CreatedAt, entity.UpdatedAt),
            auth);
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

        string normalized = (companyName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > 50)
        {
            return ServiceResult<CompanyDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Company name is required and must be 50 characters or fewer.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();

        CompanyEntity? entity = await db.Companies.FirstOrDefaultAsync(c => c.CompanyId == companyId, ct);
        if (entity is null)
        {
            return ServiceResult<CompanyDto>.Fail(ServiceErrorCode.NotFound, "Company was not found.");
        }

        bool duplicate = await db.Companies
            .AsNoTracking()
            .AnyAsync(c => c.CompanyId != companyId && c.CompanyName.ToLower() == normalized.ToLower(), ct);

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

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        entity.CompanyName = normalized;
        entity.UpdatedAt = now;

        db.AuditLogs.Add(new AuditLogEntity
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
        await tx.CommitAsync(ct);

        return ServiceResult<CompanyDto>.Ok(await BuildDtoAsync(db, entity.CompanyId, ct), auth);
    }

    public async Task<ServiceResult<CompanyDto>> SetActiveAsync(
        string? sessionToken,
        long companyId,
        bool isActive,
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

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();

        CompanyEntity? entity = await db.Companies.FirstOrDefaultAsync(c => c.CompanyId == companyId, ct);
        if (entity is null)
        {
            return ServiceResult<CompanyDto>.Fail(ServiceErrorCode.NotFound, "Company was not found.");
        }

        string oldSnapshot = JsonSerializer.Serialize(new
        {
            company_id = entity.CompanyId,
            company_name = entity.CompanyName,
            is_active = entity.IsActive
        });

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        entity.IsActive = isActive;
        entity.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        int inactivatedEmployees = 0;
        int inactivatedSupervisors = 0;

        if (!isActive)
        {
            (inactivatedEmployees, inactivatedSupervisors) = await ApplyCompanyLossStaffRulesAsync(
                db,
                companyId,
                isDeleted: false,
                now,
                ct);
        }

        db.AuditLogs.Add(new AuditLogEntity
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
                inactivated_supervisors = inactivatedSupervisors
            }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<CompanyDto>.Ok(await BuildDtoAsync(db, entity.CompanyId, ct), auth);
    }

    public async Task<ServiceResult<DeleteCompanyResult>> DeleteAsync(
        string? sessionToken,
        long companyId,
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
            return ServiceResult<DeleteCompanyResult>.FromAuthorizationFailure(auth);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();

        CompanyEntity? entity = await db.Companies.FirstOrDefaultAsync(c => c.CompanyId == companyId, ct);
        if (entity is null)
        {
            return ServiceResult<DeleteCompanyResult>.Fail(ServiceErrorCode.NotFound, "Company was not found.");
        }

        string companyName = entity.CompanyName;
        string oldSnapshot = JsonSerializer.Serialize(new
        {
            company_id = entity.CompanyId,
            company_name = entity.CompanyName,
            is_active = entity.IsActive
        });

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlRawAsync("SET LOCAL app.allow_cascade_delete = 'on';", ct);
        }

        // Identify affected employees and supervisors before cascading deletes remove employee_companies / null out company_id.
        List<long> affectedEmployeeIds = await db.Employees
            .Where(e => e.Role == AuthRepository.RoleEmployee
                        && e.Status == "ACTIVE"
                        && e.CompanyId == companyId)
            .Select(e => e.EmployeeId)
            .ToListAsync(ct);

        List<long> affectedSupervisorIds = await db.EmployeeCompanies
            .Where(ec => ec.CompanyId == companyId
                         && ec.Employee.Role == AuthRepository.RoleSupervisor
                         && ec.Employee.Status == "ACTIVE")
            .Select(ec => ec.EmployeeId)
            .Distinct()
            .ToListAsync(ct);

        // Remove rows that point at this company's own payroll categories before those categories cascade away.
        await db.Payrolls.Where(p => p.CompanyId == companyId).ExecuteDeleteAsync(ct);
        IQueryable<long> ownedItemTypes = db.PayrollItemTypes
            .Where(t => t.CompanyId == companyId)
            .Select(t => t.ItemTypeId);
        await db.EmployeeAllowances.Where(a => ownedItemTypes.Contains(a.ItemTypeId)).ExecuteDeleteAsync(ct);
        await db.EmployeeDeductions.Where(d => ownedItemTypes.Contains(d.ItemTypeId)).ExecuteDeleteAsync(ct);

        db.Companies.Remove(entity);
        await db.SaveChangesAsync(ct);

        int inactivatedEmployees = 0;
        if (affectedEmployeeIds.Count > 0)
        {
            var employeesToInactivate = await db.Employees
                .Where(e => affectedEmployeeIds.Contains(e.EmployeeId) && e.Status == "ACTIVE")
                .ToListAsync(ct);

            foreach (var emp in employeesToInactivate)
            {
                emp.CompanyId = null;
                emp.Status = "INACTIVE";
                emp.UpdatedAt = now;
                inactivatedEmployees++;
            }
        }

        int inactivatedSupervisors = 0;
        if (affectedSupervisorIds.Count > 0)
        {
            var supervisors = await db.Employees
                .Include(e => e.EmployeeCompanies)
                    .ThenInclude(ec => ec.Company)
                .Where(e => affectedSupervisorIds.Contains(e.EmployeeId) && e.Status == "ACTIVE")
                .ToListAsync(ct);

            foreach (var supervisor in supervisors)
            {
                var remainingActiveCompanies = supervisor.EmployeeCompanies
                    .Where(ec => ec.Company is not null && ec.Company.IsActive && ec.CompanyId != companyId)
                    .OrderBy(ec => ec.Company!.CompanyName, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (remainingActiveCompanies.Count == 0)
                {
                    supervisor.Status = "INACTIVE";
                    supervisor.CompanyId = null;
                    supervisor.UpdatedAt = now;
                    inactivatedSupervisors++;

                    await RevokeActiveSessionsAsync(db, supervisor.EmployeeId, now, ct);
                }
                else if (supervisor.CompanyId is null || supervisor.CompanyId == companyId)
                {
                    supervisor.CompanyId = remainingActiveCompanies[0].CompanyId;
                    supervisor.UpdatedAt = now;
                }
            }
        }

        db.AuditLogs.Add(new AuditLogEntity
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

        return ServiceResult<DeleteCompanyResult>.Ok(
            new DeleteCompanyResult(companyId, companyName, inactivatedEmployees, inactivatedSupervisors),
            auth);
    }

    private static async Task<(int InactivatedEmployees, int InactivatedSupervisors)> ApplyCompanyLossStaffRulesAsync(
        PayrollDbContext db,
        long companyId,
        bool isDeleted,
        DateTimeOffset now,
        CancellationToken ct)
    {
        int inactivatedEmployees = 0;
        var activeEmployees = await db.Employees
            .Where(e => e.Role == AuthRepository.RoleEmployee
                        && e.Status == "ACTIVE"
                        && (e.CompanyId == companyId || e.CompanyId == null))
            .ToListAsync(ct);

        foreach (var emp in activeEmployees)
        {
            emp.Status = "INACTIVE";
            if (isDeleted)
            {
                emp.CompanyId = null;
            }
            emp.UpdatedAt = now;
            inactivatedEmployees++;
        }

        int inactivatedSupervisors = 0;
        var activeSupervisors = await db.Employees
            .Include(e => e.EmployeeCompanies)
                .ThenInclude(ec => ec.Company)
            .Where(e => e.Role == AuthRepository.RoleSupervisor
                        && e.Status == "ACTIVE"
                        && e.EmployeeCompanies.Any(ec => ec.CompanyId == companyId))
            .ToListAsync(ct);

        foreach (var supervisor in activeSupervisors)
        {
            var remainingActiveCompanies = supervisor.EmployeeCompanies
                .Where(ec => ec.Company is not null && ec.Company.IsActive && ec.CompanyId != companyId)
                .OrderBy(ec => ec.Company!.CompanyName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (remainingActiveCompanies.Count == 0)
            {
                supervisor.Status = "INACTIVE";
                supervisor.UpdatedAt = now;
                inactivatedSupervisors++;

                await RevokeActiveSessionsAsync(db, supervisor.EmployeeId, now, ct);
            }
            else if (supervisor.CompanyId == companyId || supervisor.CompanyId is null)
            {
                supervisor.CompanyId = remainingActiveCompanies[0].CompanyId;
                supervisor.UpdatedAt = now;
            }
        }

        return (inactivatedEmployees, inactivatedSupervisors);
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

    private static async Task<CompanyDto> BuildDtoAsync(PayrollDbContext db, long companyId, CancellationToken ct)
    {
        return await db.Companies
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId)
            .Select(c => new CompanyDto(
                c.CompanyId,
                c.CompanyName,
                c.IsActive,
                c.Employees.Count(e => e.Role == AuthRepository.RoleEmployee && e.Status == "ACTIVE"),
                c.EmployeeCompanies.Count(ec => ec.Employee.Role == AuthRepository.RoleSupervisor && ec.Employee.Status == "ACTIVE"),
                c.CreatedAt,
                c.UpdatedAt))
            .SingleAsync(ct);
    }
}
