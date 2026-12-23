using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Services.Admin;

namespace MCT.PayrollAttendance.Data.Repositories;

public interface ICompanyRepository
{
    Task<IReadOnlyList<CompanyDto>> ListAsync(bool includeInactive, CancellationToken ct = default);

    Task<bool> ExistsByNameAsync(
        PayrollDbContext db,
        string companyName,
        long? excludeCompanyId = null,
        CancellationToken ct = default);

    Task<CompanyEntity?> GetByIdForUpdateAsync(
        PayrollDbContext db,
        long companyId,
        CancellationToken ct = default);

    Task<CompanyDto> BuildDtoAsync(
        PayrollDbContext db,
        long companyId,
        CancellationToken ct = default);

    Task EnableCascadeDeleteAsync(PayrollDbContext db, CancellationToken ct = default);

    Task<List<long>> GetActiveEmployeeIdsAsync(
        PayrollDbContext db,
        long companyId,
        CancellationToken ct = default);

    Task<List<long>> GetActiveSupervisorIdsForCompanyAsync(
        PayrollDbContext db,
        long companyId,
        CancellationToken ct = default);

    Task<int> InactivateEmployeesAsync(
        PayrollDbContext db,
        long companyId,
        bool clearCompanyId,
        DateTimeOffset now,
        long? actorEmployeeId = null,
        string? companyName = null,
        string? reason = null,
        CancellationToken ct = default);

    Task<int> InactivateEmployeesByIdsAsync(
        PayrollDbContext db,
        IReadOnlyCollection<long> employeeIds,
        bool clearCompanyId,
        DateTimeOffset now,
        long? actorEmployeeId = null,
        long? sourceCompanyId = null,
        string? sourceCompanyName = null,
        string? reason = null,
        CancellationToken ct = default);

    Task<int> ReassignOrInactivateSupervisorsAsync(
        PayrollDbContext db,
        long lostCompanyId,
        IReadOnlyCollection<long>? candidateSupervisorIds,
        bool clearCompanyIdOnInactivate,
        DateTimeOffset now,
        long? actorEmployeeId = null,
        string? lostCompanyName = null,
        string? reason = null,
        CancellationToken ct = default);

    void Add(PayrollDbContext db, CompanyEntity entity);

    void Remove(PayrollDbContext db, CompanyEntity entity);

    void AddAuditLog(PayrollDbContext db, AuditLogEntity entry);
}

/// <summary>
/// EF Core repository for company queries, PostgreSQL row locking, and staff/session cascade updates.
/// </summary>
public sealed class CompanyRepository : ICompanyRepository
{
    private readonly Func<PayrollDbContext> _contextFactory;

    public CompanyRepository(Func<PayrollDbContext>? contextFactory = null)
    {
        _contextFactory = contextFactory ?? DbContextFactory.Create;
    }

    public async Task<IReadOnlyList<CompanyDto>> ListAsync(bool includeInactive, CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        IQueryable<CompanyEntity> query = db.Companies.AsNoTracking();
        if (!includeInactive)
        {
            query = query.Where(c => c.IsActive);
        }

        return await query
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
    }

    public async Task<bool> ExistsByNameAsync(
        PayrollDbContext db,
        string companyName,
        long? excludeCompanyId = null,
        CancellationToken ct = default)
    {
        string normalizedLower = companyName.ToLowerInvariant();
        IQueryable<CompanyEntity> query = db.Companies.AsNoTracking();
        if (excludeCompanyId.HasValue)
        {
            query = query.Where(c => c.CompanyId != excludeCompanyId.Value);
        }

        return await query.AnyAsync(c => c.CompanyName.ToLower() == normalizedLower, ct);
    }

    public async Task<CompanyEntity?> GetByIdForUpdateAsync(
        PayrollDbContext db,
        long companyId,
        CancellationToken ct = default)
    {
        if (db.Database.IsNpgsql())
        {
            return await db.Companies
                .FromSqlInterpolated($"SELECT * FROM companies WHERE company_id = {companyId} FOR UPDATE")
                .FirstOrDefaultAsync(ct);
        }

        return await db.Companies.FirstOrDefaultAsync(c => c.CompanyId == companyId, ct);
    }

    public async Task<CompanyDto> BuildDtoAsync(
        PayrollDbContext db,
        long companyId,
        CancellationToken ct = default)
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

    public async Task EnableCascadeDeleteAsync(PayrollDbContext db, CancellationToken ct = default)
    {
        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlRawAsync("SET LOCAL app.allow_cascade_delete = 'on';", ct);
        }
    }

    public Task<List<long>> GetActiveEmployeeIdsAsync(
        PayrollDbContext db,
        long companyId,
        CancellationToken ct = default)
    {
        return db.Employees
            .Where(e => e.Role == AuthRepository.RoleEmployee
                        && e.Status == "ACTIVE"
                        && e.CompanyId == companyId)
            .Select(e => e.EmployeeId)
            .ToListAsync(ct);
    }

    public Task<List<long>> GetActiveSupervisorIdsForCompanyAsync(
        PayrollDbContext db,
        long companyId,
        CancellationToken ct = default)
    {
        return db.EmployeeCompanies
            .Where(ec => ec.CompanyId == companyId
                         && ec.Employee.Role == AuthRepository.RoleSupervisor
                         && ec.Employee.Status == "ACTIVE")
            .Select(ec => ec.EmployeeId)
            .Distinct()
            .ToListAsync(ct);
    }

    public async Task<int> InactivateEmployeesAsync(
        PayrollDbContext db,
        long companyId,
        bool clearCompanyId,
        DateTimeOffset now,
        long? actorEmployeeId = null,
        string? companyName = null,
        string? reason = null,
        CancellationToken ct = default)
    {
        var activeEmployees = await db.Employees
            .Where(e => e.Role == AuthRepository.RoleEmployee
                        && e.Status == "ACTIVE"
                        && e.CompanyId == companyId)
            .ToListAsync(ct);

        foreach (var emp in activeEmployees)
        {
            long? oldCompanyId = emp.CompanyId;
            string oldStatus = emp.Status;
            emp.Status = "INACTIVE";
            if (clearCompanyId)
            {
                emp.CompanyId = null;
            }
            emp.UpdatedAt = now;

            if (actorEmployeeId.HasValue)
            {
                db.AuditLogs.Add(new AuditLogEntity
                {
                    EmployeeId = actorEmployeeId.Value,
                    CompanyId = emp.CompanyId,
                    Module = "EMPLOYEE",
                    Action = "DEACTIVATE",
                    TableName = "employees",
                    RecordId = emp.EmployeeId,
                    OldValues = JsonSerializer.Serialize(new { company_id = oldCompanyId, status = oldStatus }),
                    NewValues = JsonSerializer.Serialize(new
                    {
                        company_id = emp.CompanyId,
                        status = emp.Status,
                        reason = reason ?? "company_deactivated",
                        source_company_id = companyId,
                        source_company_name = companyName
                    }),
                    CreatedAt = now
                });
            }
        }

        return activeEmployees.Count;
    }

    public async Task<int> InactivateEmployeesByIdsAsync(
        PayrollDbContext db,
        IReadOnlyCollection<long> employeeIds,
        bool clearCompanyId,
        DateTimeOffset now,
        long? actorEmployeeId = null,
        long? sourceCompanyId = null,
        string? sourceCompanyName = null,
        string? reason = null,
        CancellationToken ct = default)
    {
        if (employeeIds.Count == 0)
        {
            return 0;
        }

        var employeesToInactivate = await db.Employees
            .Where(e => employeeIds.Contains(e.EmployeeId) && e.Status == "ACTIVE")
            .ToListAsync(ct);

        foreach (var emp in employeesToInactivate)
        {
            long? oldCompanyId = emp.CompanyId;
            string oldStatus = emp.Status;
            emp.Status = "INACTIVE";
            if (clearCompanyId)
            {
                emp.CompanyId = null;
            }
            emp.UpdatedAt = now;

            if (actorEmployeeId.HasValue)
            {
                db.AuditLogs.Add(new AuditLogEntity
                {
                    EmployeeId = actorEmployeeId.Value,
                    CompanyId = emp.CompanyId,
                    Module = "EMPLOYEE",
                    Action = "DEACTIVATE",
                    TableName = "employees",
                    RecordId = emp.EmployeeId,
                    OldValues = JsonSerializer.Serialize(new { company_id = oldCompanyId, status = oldStatus }),
                    NewValues = JsonSerializer.Serialize(new
                    {
                        company_id = emp.CompanyId,
                        status = emp.Status,
                        reason = reason ?? "company_deleted",
                        source_company_id = sourceCompanyId,
                        source_company_name = sourceCompanyName
                    }),
                    CreatedAt = now
                });
            }
        }

        return employeesToInactivate.Count;
    }

    public async Task<int> ReassignOrInactivateSupervisorsAsync(
        PayrollDbContext db,
        long lostCompanyId,
        IReadOnlyCollection<long>? candidateSupervisorIds,
        bool clearCompanyIdOnInactivate,
        DateTimeOffset now,
        long? actorEmployeeId = null,
        string? lostCompanyName = null,
        string? reason = null,
        CancellationToken ct = default)
    {
        List<EmployeeEntity> supervisors;
        if (candidateSupervisorIds is not null)
        {
            if (candidateSupervisorIds.Count == 0)
            {
                return 0;
            }

            supervisors = await db.Employees
                .Include(e => e.EmployeeCompanies)
                    .ThenInclude(ec => ec.Company)
                .Where(e => candidateSupervisorIds.Contains(e.EmployeeId) && e.Status == "ACTIVE")
                .ToListAsync(ct);
        }
        else
        {
            supervisors = await db.Employees
                .Include(e => e.EmployeeCompanies)
                    .ThenInclude(ec => ec.Company)
                .Where(e => e.Role == AuthRepository.RoleSupervisor
                            && e.Status == "ACTIVE"
                            && e.EmployeeCompanies.Any(ec => ec.CompanyId == lostCompanyId))
                .ToListAsync(ct);
        }

        int inactivatedSupervisors = 0;
        foreach (var supervisor in supervisors)
        {
            var remainingActiveCompanies = supervisor.EmployeeCompanies
                .Where(ec => ec.Company is not null && ec.Company.IsActive && ec.CompanyId != lostCompanyId)
                .OrderBy(ec => ec.Company!.CompanyName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (remainingActiveCompanies.Count == 0)
            {
                long? oldCompanyId = supervisor.CompanyId;
                string oldStatus = supervisor.Status;
                supervisor.Status = "INACTIVE";
                if (clearCompanyIdOnInactivate)
                {
                    supervisor.CompanyId = null;
                }
                supervisor.UpdatedAt = now;
                inactivatedSupervisors++;

                var openSessions = await db.AuthSessions
                    .Where(s => s.EmployeeId == supervisor.EmployeeId && s.RevokedAt == null)
                    .ToListAsync(ct);

                foreach (var session in openSessions)
                {
                    session.RevokedAt = now;
                }

                if (actorEmployeeId.HasValue)
                {
                    db.AuditLogs.Add(new AuditLogEntity
                    {
                        EmployeeId = actorEmployeeId.Value,
                        CompanyId = supervisor.CompanyId,
                        Module = "USER",
                        Action = "DEACTIVATE",
                        TableName = "employees",
                        RecordId = supervisor.EmployeeId,
                        OldValues = JsonSerializer.Serialize(new { company_id = oldCompanyId, status = oldStatus }),
                        NewValues = JsonSerializer.Serialize(new
                        {
                            company_id = supervisor.CompanyId,
                            status = supervisor.Status,
                            reason = reason ?? (clearCompanyIdOnInactivate ? "company_deleted" : "company_deactivated"),
                            source_company_id = lostCompanyId,
                            source_company_name = lostCompanyName
                        }),
                        CreatedAt = now
                    });
                }
            }
            else if (supervisor.CompanyId == lostCompanyId || supervisor.CompanyId is null)
            {
                long? oldCompanyId = supervisor.CompanyId;
                supervisor.CompanyId = remainingActiveCompanies[0].CompanyId;
                supervisor.UpdatedAt = now;

                if (actorEmployeeId.HasValue)
                {
                    db.AuditLogs.Add(new AuditLogEntity
                    {
                        EmployeeId = actorEmployeeId.Value,
                        CompanyId = supervisor.CompanyId,
                        Module = "USER",
                        Action = "REASSIGN",
                        TableName = "employees",
                        RecordId = supervisor.EmployeeId,
                        OldValues = JsonSerializer.Serialize(new { company_id = oldCompanyId }),
                        NewValues = JsonSerializer.Serialize(new
                        {
                            company_id = supervisor.CompanyId,
                            reason = reason ?? (clearCompanyIdOnInactivate ? "company_deleted" : "company_deactivated"),
                            source_company_id = lostCompanyId,
                            source_company_name = lostCompanyName
                        }),
                        CreatedAt = now
                    });
                }
            }
        }

        return inactivatedSupervisors;
    }

    public void Add(PayrollDbContext db, CompanyEntity entity) => db.Companies.Add(entity);

    public void Remove(PayrollDbContext db, CompanyEntity entity) => db.Companies.Remove(entity);

    public void AddAuditLog(PayrollDbContext db, AuditLogEntity entry) => db.AuditLogs.Add(entry);
}
