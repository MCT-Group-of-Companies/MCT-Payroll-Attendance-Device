using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;

namespace MCT.PayrollAttendance.Data;

/// <summary>
/// Idempotent database seeding helpers.
/// </summary>
public static class DatabaseSeeder
{
    /// <summary>
    /// Ensures the initial ADMIN employee, default company, and employee_companies link exist
    /// (idempotent by case-insensitive username, employee_email, or employee_code).
    /// </summary>
    public static async Task<EmployeeEntity> SeedAdminAsync(
        string username,
        string fullName,
        string email,
        string password,
        string companyName = "MCT",
        string employeeCode = "ADMIN-001",
        Func<PayrollDbContext>? contextFactory = null,
        CancellationToken ct = default)
    {
        contextFactory ??= DbContextFactory.Create;
        await using var db = contextFactory();

        string normalizedUsername = username.Trim();
        string normalizedUsernameLower = normalizedUsername.ToLowerInvariant();
        string? normalizedEmail = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        string? normalizedEmailLower = normalizedEmail?.ToLowerInvariant();
        string normalizedCompanyName = string.IsNullOrWhiteSpace(companyName) ? "MCT" : companyName.Trim();
        string normalizedCompanyNameLower = normalizedCompanyName.ToLowerInvariant();
        string normalizedEmployeeCode = string.IsNullOrWhiteSpace(employeeCode) ? "ADMIN-001" : employeeCode.Trim();
        string normalizedEmployeeCodeLower = normalizedEmployeeCode.ToLowerInvariant();

        var existing = await db.Employees
            .Include(e => e.EmployeeCompanies)
            .FirstOrDefaultAsync(
                e => (e.Username != null && e.Username.ToLower() == normalizedUsernameLower)
                     || (normalizedEmailLower != null && e.EmployeeEmail != null && e.EmployeeEmail.ToLower() == normalizedEmailLower)
                     || e.EmployeeCode.ToLower() == normalizedEmployeeCodeLower,
                ct);

        if (existing is not null)
        {
            bool hasCompanyLink = existing.EmployeeCompanies.Any(ec => ec.CompanyId == existing.CompanyId)
                || await db.EmployeeCompanies.AnyAsync(
                    ec => ec.EmployeeId == existing.EmployeeId && ec.CompanyId == existing.CompanyId,
                    ct);

            if (!hasCompanyLink)
            {
                db.EmployeeCompanies.Add(new EmployeeCompanyEntity
                {
                    EmployeeId = existing.EmployeeId,
                    CompanyId = existing.CompanyId,
                    CreatedAt = DateTimeOffset.UtcNow
                });
                await db.SaveChangesAsync(ct);
            }

            return existing;
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;

        var company = await db.Companies.FirstOrDefaultAsync(
            c => c.CompanyName.ToLower() == normalizedCompanyNameLower,
            ct);

        if (company is null)
        {
            company = new CompanyEntity
            {
                CompanyName = normalizedCompanyName,
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.Companies.Add(company);
            await db.SaveChangesAsync(ct);
        }

        var admin = new EmployeeEntity
        {
            CompanyId = company.CompanyId,
            EmployeeCode = normalizedEmployeeCode,
            EmployeeName = fullName.Trim(),
            EmployeeEmail = normalizedEmail,
            Status = "ACTIVE",
            Role = AuthRepository.RoleAdmin,
            Username = normalizedUsername,
            PasswordHash = AuthRepository.HashPassword(password),
            CreatedAt = now,
            UpdatedAt = now
        };

        db.Employees.Add(admin);
        await db.SaveChangesAsync(ct);

        db.EmployeeCompanies.Add(new EmployeeCompanyEntity
        {
            EmployeeId = admin.EmployeeId,
            CompanyId = company.CompanyId,
            CreatedAt = now
        });
        await db.SaveChangesAsync(ct);

        return admin;
    }
}
