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
    /// (idempotent by case-insensitive employee_email or employee_code).
    /// Authentication credentials live in Supabase Auth (auth.users).
    /// </summary>
    public static async Task<EmployeeEntity> SeedAdminAsync(
        string fullName,
        string email,
        Guid? authUserId = null,
        string companyName = "MCT",
        string employeeCode = "ADMIN-001",
        Func<PayrollDbContext>? contextFactory = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            throw new ArgumentException("Admin full name is required.", nameof(fullName));
        }

        if (string.IsNullOrWhiteSpace(email))
        {
            throw new ArgumentException("Admin email address is required.", nameof(email));
        }

        contextFactory ??= DbContextFactory.Create;
        await using var db = contextFactory();

        string normalizedEmail = email.Trim().ToLowerInvariant();
        string normalizedCompanyName = string.IsNullOrWhiteSpace(companyName) ? "MCT" : companyName.Trim();
        string normalizedCompanyNameLower = normalizedCompanyName.ToLowerInvariant();
        string normalizedEmployeeCode = string.IsNullOrWhiteSpace(employeeCode) ? "ADMIN-001" : employeeCode.Trim();
        string normalizedEmployeeCodeLower = normalizedEmployeeCode.ToLowerInvariant();

        var existing = await db.Employees
            .Include(e => e.EmployeeCompanies)
            .FirstOrDefaultAsync(
                e => (e.EmployeeEmail != null && e.EmployeeEmail.ToLower() == normalizedEmail)
                     || e.EmployeeCode.ToLower() == normalizedEmployeeCodeLower,
                ct);

        if (existing is not null)
        {
            bool changed = false;

            if (authUserId.HasValue && existing.AuthUserId != authUserId)
            {
                existing.AuthUserId = authUserId;
                existing.UpdatedAt = DateTimeOffset.UtcNow;
                changed = true;
            }

            if (existing.EmployeeCompanies.Count == 0
                && !await db.EmployeeCompanies.AnyAsync(ec => ec.EmployeeId == existing.EmployeeId, ct))
            {
                var fallbackCompany = await db.Companies.FirstOrDefaultAsync(
                    c => c.CompanyName.ToLower() == normalizedCompanyNameLower,
                    ct);

                if (fallbackCompany is null)
                {
                    DateTimeOffset linkNow = DateTimeOffset.UtcNow;
                    fallbackCompany = new CompanyEntity
                    {
                        CompanyName = normalizedCompanyName,
                        IsActive = true,
                        CreatedAt = linkNow,
                        UpdatedAt = linkNow
                    };
                    db.Companies.Add(fallbackCompany);
                    await db.SaveChangesAsync(ct);
                }

                db.EmployeeCompanies.Add(new EmployeeCompanyEntity
                {
                    EmployeeId = existing.EmployeeId,
                    CompanyId = fallbackCompany.CompanyId,
                    CreatedAt = DateTimeOffset.UtcNow
                });
                changed = true;
            }

            if (changed)
            {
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
                UpdatedAt = now,
                Shifts = [ShiftEntity.First(now)]
            };
            db.Companies.Add(company);
            await db.SaveChangesAsync(ct);
        }

        var admin = new EmployeeEntity
        {
            EmployeeCode = normalizedEmployeeCode,
            EmployeeName = fullName.Trim(),
            EmployeeEmail = normalizedEmail,
            Status = "ACTIVE",
            Role = AuthRepository.RoleAdmin,
            AuthUserId = authUserId,
            FailedLoginAttempts = 0,
            LockedUntil = null,
            DateHired = DateOnly.FromDateTime(now.LocalDateTime),
            Shift = "MORNING",
            WorkingDays = "0111110",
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
