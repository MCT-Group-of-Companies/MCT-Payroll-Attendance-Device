using System.Data;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Data.Repositories;

public interface IEmployeeRepository
{
    Task<IReadOnlyList<EmployeeRecord>> GetAllAsync(CancellationToken ct = default);

    Task<IReadOnlyList<EmployeeRecord>> GetAllAsync(long? companyId, CancellationToken ct = default);

    Task<EmployeeRecord?> GetByCodeAsync(string employeeCode, CancellationToken ct = default);

    Task UpsertAsync(EmployeeRecord record, CancellationToken ct = default);

    Task<string> GetNextEmployeeCodeAsync(PayrollDbContext db, int year, CancellationToken ct = default);

    Task<string> GetNextStaffCodeAsync(PayrollDbContext db, string prefix, CancellationToken ct = default);

    Task<bool> ExistsByEmailAsync(
        PayrollDbContext db,
        string normalizedEmail,
        long? excludeEmployeeId = null,
        CancellationToken ct = default);

    Task<bool> ExistsByCodeAsync(
        PayrollDbContext db,
        string normalizedCode,
        long? excludeEmployeeId = null,
        CancellationToken ct = default);
}

/// <summary>
/// Repository for employee records, companies, and salary profiles.
/// </summary>
public sealed class EmployeeRepository : IEmployeeRepository
{
    private readonly Func<PayrollDbContext> _contextFactory;

    public EmployeeRepository(Func<PayrollDbContext>? contextFactory = null)
    {
        _contextFactory = contextFactory ?? DbContextFactory.Create;
    }

    public Task<IReadOnlyList<EmployeeRecord>> GetAllAsync(CancellationToken ct = default) =>
        GetAllAsync(null, ct);

    public async Task<IReadOnlyList<EmployeeRecord>> GetAllAsync(long? companyId, CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        var query = db.Employees
            .AsNoTracking()
            .Include(e => e.EmployeeCompanies)
                .ThenInclude(ec => ec.Company)
            .Include(e => e.AssignedShift)
            .Include(e => e.Salary)
            .Include(e => e.Allowances.Where(a => a.Status == "ACTIVE"))
            .AsQueryable();

        if (companyId.HasValue)
        {
            query = query.Where(e => e.EmployeeCompanies.Any(ec => ec.CompanyId == companyId.Value));
        }

        var entities = await query
            .OrderBy(e => e.EmployeeCode)
            .ToListAsync(ct);

        return entities.Select(MapToRecord).ToList();
    }

    public async Task<EmployeeRecord?> GetByCodeAsync(string employeeCode, CancellationToken ct = default)
    {
        string normalized = employeeCode.Trim().ToLowerInvariant();
        await using var db = _contextFactory();
        var entity = await db.Employees
            .AsNoTracking()
            .Include(e => e.EmployeeCompanies)
                .ThenInclude(ec => ec.Company)
            .Include(e => e.AssignedShift)
            .Include(e => e.Salary)
            .Include(e => e.Allowances.Where(a => a.Status == "ACTIVE"))
            .FirstOrDefaultAsync(e => e.EmployeeCode.ToLower() == normalized, ct);

        return entity is null ? null : MapToRecord(entity);
    }

    public async Task<string> GetNextEmployeeCodeAsync(PayrollDbContext db, int year, CancellationToken ct = default)
    {
        return await GetNextStaffCodeAsync(db, $"EMP-{year}-", ct);
    }

    public async Task<string> GetNextStaffCodeAsync(PayrollDbContext db, string prefix, CancellationToken ct = default)
    {
        List<string> existingCodes = await db.Employees
            .AsNoTracking()
            .Where(e => e.EmployeeCode.StartsWith(prefix))
            .Select(e => e.EmployeeCode)
            .ToListAsync(ct);

        int maxSuffix = 0;
        foreach (string code in existingCodes)
        {
            if (code.Length > prefix.Length
                && int.TryParse(code.AsSpan(prefix.Length), out int suffix)
                && suffix > maxSuffix)
            {
                maxSuffix = suffix;
            }
        }

        return $"{prefix}{maxSuffix + 1:D3}";
    }

    public Task<bool> ExistsByEmailAsync(
        PayrollDbContext db,
        string normalizedEmail,
        long? excludeEmployeeId = null,
        CancellationToken ct = default)
    {
        string lower = normalizedEmail.Trim().ToLowerInvariant();
        return db.Employees
            .AsNoTracking()
            .AnyAsync(e => (!excludeEmployeeId.HasValue || e.EmployeeId != excludeEmployeeId.Value)
                           && e.EmployeeEmail != null
                           && e.EmployeeEmail.ToLower() == lower, ct);
    }

    public Task<bool> ExistsByCodeAsync(
        PayrollDbContext db,
        string normalizedCode,
        long? excludeEmployeeId = null,
        CancellationToken ct = default)
    {
        string lower = normalizedCode.Trim().ToLowerInvariant();
        return db.Employees
            .AsNoTracking()
            .AnyAsync(e => (!excludeEmployeeId.HasValue || e.EmployeeId != excludeEmployeeId.Value)
                           && e.EmployeeCode.ToLower() == lower, ct);
    }

    public async Task UpsertAsync(EmployeeRecord record, CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        var targetCompanyIds = new List<long>();
        if (record.AssignedCompanies is { Count: > 0 })
        {
            targetCompanyIds.AddRange(record.AssignedCompanies.Select(c => c.CompanyId).Distinct());
        }
        else if (!string.IsNullOrWhiteSpace(record.CompanyNames) && !string.Equals(record.CompanyNames, "Unassigned", StringComparison.OrdinalIgnoreCase))
        {
            var names = record.CompanyNames
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (string name in names)
            {
                var company = await db.Companies.FirstOrDefaultAsync(c => c.CompanyName == name, ct);
                if (company is null)
                {
                    company = new CompanyEntity
                    {
                        CompanyName = name,
                        IsActive = true,
                        CreatedAt = now,
                        UpdatedAt = now,
                        Shifts = [ShiftEntity.First(now)]
                    };
                    db.Companies.Add(company);
                    await db.SaveChangesAsync(ct);
                }

                targetCompanyIds.Add(company.CompanyId);
            }
        }
        long? primaryCompanyId = targetCompanyIds.Count > 0 ? targetCompanyIds[0] : null;
        long? defaultShiftId = primaryCompanyId.HasValue
            ? await db.Shifts
                .Where(s => s.CompanyId == primaryCompanyId.Value && s.IsDefault)
                .Select(s => (long?)s.ShiftId)
                .FirstOrDefaultAsync(ct)
            : null;

        string normalizedCode = record.EmployeeId.Trim().ToUpperInvariant();
        string normalizedCodeLower = normalizedCode.ToLowerInvariant();
        EmployeeEntity? entity = record.DbEmployeeId is > 0
            ? await db.Employees
                .Include(e => e.Salary)
                .Include(e => e.EmployeeCompanies)
                .FirstOrDefaultAsync(e => e.EmployeeId == record.DbEmployeeId.Value, ct)
            : await db.Employees
                .Include(e => e.Salary)
                .Include(e => e.EmployeeCompanies)
                .FirstOrDefaultAsync(e => e.EmployeeCode.ToLower() == normalizedCodeLower, ct);

        List<long> previousCompanyIds = entity?.EmployeeCompanies.Select(ec => ec.CompanyId).ToList() ?? [];

        string normalizedStatus = record.Status.Trim().ToUpperInvariant() switch
        {
            "ACTIVE" => "ACTIVE",
            "INACTIVE" => "INACTIVE",
            "RESIGNED" => "RESIGNED",
            "TERMINATED" => "TERMINATED",
            _ => "ACTIVE"
        };

        string normalizedShift = string.Equals(record.Shift?.Trim(), "NIGHT", StringComparison.OrdinalIgnoreCase)
            ? "NIGHT"
            : "MORNING";
        string workingDays = EmployeeDirectoryService.FormatWorkingDays(record.WorkingDays);
        DateOnly dateHired = DateOnly.FromDateTime(record.DateHired.Date);
        string? normalizedEmail = string.IsNullOrWhiteSpace(record.Email) ? null : record.Email.Trim().ToLowerInvariant();

        if (entity is null)
        {
            entity = new EmployeeEntity
            {
                ShiftId = defaultShiftId,
                EmployeeCode = normalizedCode,
                EmployeeName = record.FullName.Trim(),
                EmployeeEmail = normalizedEmail,
                Status = normalizedStatus,
                Role = AuthRepository.RoleEmployee,
                DateHired = dateHired,
                Shift = normalizedShift,
                WorkingDays = workingDays,
                FailedLoginAttempts = 0,
                LockedUntil = null,
                LastLoginAt = null,
                CreatedAt = now,
                UpdatedAt = now,
                Salary = new EmployeeSalaryEntity
                {
                    SalaryType = "DAILY",
                    BasicSalary = record.BasicSalary,
                    CreatedAt = now,
                    UpdatedAt = now
                }
            };

            foreach (long cid in targetCompanyIds.Distinct())
            {
                entity.EmployeeCompanies.Add(new EmployeeCompanyEntity
                {
                    CompanyId = cid,
                    CreatedAt = now
                });
            }

            db.Employees.Add(entity);
        }
        else
        {
            entity.EmployeeCode = normalizedCode;
            if (entity.ShiftId is null)
            {
                entity.ShiftId = defaultShiftId;
            }
            entity.EmployeeName = record.FullName.Trim();
            entity.EmployeeEmail = normalizedEmail;
            entity.Status = normalizedStatus;
            entity.DateHired = dateHired;
            entity.Shift = normalizedShift;
            entity.WorkingDays = workingDays;
            entity.UpdatedAt = now;

            var targetSet = targetCompanyIds.ToHashSet();
            var toRemove = entity.EmployeeCompanies.Where(ec => !targetSet.Contains(ec.CompanyId)).ToList();
            if (toRemove.Count > 0)
            {
                db.EmployeeCompanies.RemoveRange(toRemove);
            }

            foreach (long cid in targetSet)
            {
                if (!entity.EmployeeCompanies.Any(ec => ec.CompanyId == cid))
                {
                    db.EmployeeCompanies.Add(new EmployeeCompanyEntity
                    {
                        EmployeeId = entity.EmployeeId,
                        CompanyId = cid,
                        CreatedAt = now
                    });
                }
            }

            if (entity.Salary is null)
            {
                entity.Salary = new EmployeeSalaryEntity
                {
                    EmployeeId = entity.EmployeeId,
                    SalaryType = "DAILY",
                    BasicSalary = record.BasicSalary,
                    CreatedAt = now,
                    UpdatedAt = now
                };
            }
            else
            {
                entity.Salary.BasicSalary = record.BasicSalary;
                entity.Salary.UpdatedAt = now;
            }
        }

        await db.SaveChangesAsync(ct);
        await DeductionCompanyRules.ApplyAsync(db, [entity.EmployeeId], actorEmployeeId: null, now, ct, previousCompanyIds);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static EmployeeRecord MapToRecord(EmployeeEntity e)
    {
        string initials = BuildInitials(e.EmployeeName);
        decimal basicSalary = e.Salary?.BasicSalary ?? 0m;
        decimal allowances = e.Allowances.Sum(a => a.Amount);
        string status = char.ToUpperInvariant(e.Status[0]) + e.Status[1..].ToLowerInvariant();
        List<AssignedCompanyInfo> assignedCompanies = e.EmployeeCompanies
            .Where(ec => ec.Company is not null && ec.Company.IsActive)
            .Select(ec => new AssignedCompanyInfo(ec.CompanyId, ec.Company!.CompanyName))
            .DistinctBy(c => c.CompanyId)
            .OrderBy(c => c.CompanyName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        string companyNames = assignedCompanies.Count > 0
            ? string.Join(", ", assignedCompanies.Select(c => c.CompanyName))
            : "Unassigned";

        return new EmployeeRecord(
            EmployeeId: e.EmployeeCode,
            Initials: initials,
            FullName: e.EmployeeName,
            CompanyNames: companyNames,
            Shift: EmployeeDirectoryService.FormatShiftDisplay(e.Shift),
            Status: status,
            DateHired: e.DateHired.ToDateTime(TimeOnly.MinValue),
            Email: e.EmployeeEmail ?? string.Empty,
            BasicSalary: basicSalary,
            Allowances: allowances,
            WorkingDays: EmployeeDirectoryService.ParseWorkingDays(e.WorkingDays),
            AssignedCompanies: assignedCompanies,
            DbEmployeeId: e.EmployeeId,
            DatabaseId: e.EmployeeId,
            ShiftName: e.AssignedShift?.ShiftName ?? string.Empty);
    }

    private static string BuildInitials(string fullName)
    {
        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "??",
            1 => parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant(),
            _ => $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}"
        };
    }
}
