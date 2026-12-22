using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Models;

namespace MCT.PayrollAttendance.Data.Repositories;

/// <summary>
/// Repository for employee records, companies, and salary profiles.
/// </summary>
public sealed class EmployeeRepository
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
            .Include(e => e.Company)
            .Include(e => e.Salary)
            .Include(e => e.Allowances.Where(a => a.Status == "ACTIVE"))
            .Where(e => e.Role == AuthRepository.RoleEmployee);

        if (companyId.HasValue)
        {
            query = query.Where(e => e.CompanyId == companyId.Value);
        }

        var entities = await query
            .OrderBy(e => e.EmployeeCode)
            .ToListAsync(ct);

        return entities.Select(MapToRecord).ToList();
    }

    public async Task<EmployeeRecord?> GetByCodeAsync(string employeeCode, CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        var entity = await db.Employees
            .AsNoTracking()
            .Include(e => e.Company)
            .Include(e => e.Salary)
            .Include(e => e.Allowances.Where(a => a.Status == "ACTIVE"))
            .FirstOrDefaultAsync(e => e.Role == AuthRepository.RoleEmployee && e.EmployeeCode == employeeCode, ct);

        return entity is null ? null : MapToRecord(entity);
    }

    public async Task UpsertAsync(EmployeeRecord record, CancellationToken ct = default)
    {
        await using var db = _contextFactory();

        var company = await db.Companies
            .FirstOrDefaultAsync(c => c.CompanyName == record.Company, ct);
        if (company is null)
        {
            company = new CompanyEntity
            {
                CompanyName = record.Company,
                IsActive = true
            };
            db.Companies.Add(company);
            await db.SaveChangesAsync(ct);
        }

        var entity = await db.Employees
            .Include(e => e.Salary)
            .FirstOrDefaultAsync(e => e.EmployeeCode == record.EmployeeId, ct);

        string normalizedStatus = record.Status.Trim().ToUpperInvariant() switch
        {
            "ACTIVE" => "ACTIVE",
            "INACTIVE" => "INACTIVE",
            "RESIGNED" => "RESIGNED",
            "TERMINATED" => "TERMINATED",
            _ => "ACTIVE"
        };

        string? normalizedEmail = string.IsNullOrWhiteSpace(record.Email) ? null : record.Email.Trim();
        string? normalizedDepartment = string.IsNullOrWhiteSpace(record.Department) ? null : record.Department.Trim();

        if (entity is null)
        {
            entity = new EmployeeEntity
            {
                CompanyId = company.CompanyId,
                EmployeeCode = record.EmployeeId.Trim(),
                EmployeeName = record.FullName.Trim(),
                EmployeeEmail = normalizedEmail,
                Department = normalizedDepartment,
                Status = normalizedStatus,
                Role = AuthRepository.RoleEmployee,
                PasswordHash = null,
                FailedLoginAttempts = 0,
                LockedUntil = null,
                LastLoginAt = null,
                Salary = new EmployeeSalaryEntity
                {
                    SalaryType = "MONTHLY",
                    BasicSalary = record.BasicSalary
                }
            };
            db.Employees.Add(entity);
        }
        else
        {
            entity.CompanyId = company.CompanyId;
            entity.EmployeeName = record.FullName.Trim();
            entity.EmployeeEmail = normalizedEmail;
            entity.Department = normalizedDepartment;
            entity.Status = normalizedStatus;

            if (entity.Salary is null)
            {
                entity.Salary = new EmployeeSalaryEntity
                {
                    EmployeeId = entity.EmployeeId,
                    SalaryType = "MONTHLY",
                    BasicSalary = record.BasicSalary
                };
            }
            else
            {
                entity.Salary.BasicSalary = record.BasicSalary;
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private static EmployeeRecord MapToRecord(EmployeeEntity e)
    {
        string initials = BuildInitials(e.EmployeeName);
        decimal basicSalary = e.Salary?.BasicSalary ?? 0m;
        decimal allowances = e.Allowances.Sum(a => a.Amount);
        string status = char.ToUpperInvariant(e.Status[0]) + e.Status[1..].ToLowerInvariant();

        return new EmployeeRecord(
            EmployeeId: e.EmployeeCode,
            Initials: initials,
            FullName: e.EmployeeName,
            Company: e.Company?.CompanyName ?? "Unassigned",
            Department: e.Department ?? "General",
            Position: e.Salary?.SalaryType == "DAILY" ? "Daily Staff" : "Staff",
            EmploymentType: "Regular",
            Status: status,
            DateHired: e.CreatedAt.LocalDateTime.Date,
            Email: e.EmployeeEmail ?? string.Empty,
            Phone: string.Empty,
            BasicSalary: basicSalary,
            Allowances: allowances,
            WorkingDays: [false, true, true, true, true, true, false]);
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
