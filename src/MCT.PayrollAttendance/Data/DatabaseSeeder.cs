using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Utils;

namespace MCT.PayrollAttendance.Data;

/// <summary>
/// Idempotent database seeding helpers.
/// </summary>
public static class DatabaseSeeder
{
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;

    /// <summary>
    /// Ensures the initial ADMIN employee, default company, and employee_companies link exist
    /// (idempotent by case-insensitive employee_email or employee_code), and upgrades existing 100k PBKDF2 hashes to 600k.
    /// </summary>
    public static async Task<EmployeeEntity> SeedAdminAsync(
        string fullName,
        string email,
        string password,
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

        if (string.IsNullOrEmpty(password)
            || password.Length < MinPasswordLength
            || password.Length > MaxPasswordLength
            || password.Any(char.IsControl))
        {
            throw new ArgumentException(
                $"Admin password must be between {MinPasswordLength} and {MaxPasswordLength} characters and contain no control characters.",
                nameof(password));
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

            if (!string.IsNullOrWhiteSpace(existing.PasswordHash)
                && PasswordHasher.VerifyPassword(password, existing.PasswordHash, out bool needsRehash)
                && needsRehash)
            {
                existing.PasswordHash = PasswordHasher.HashPassword(password);
                existing.UpdatedAt = DateTimeOffset.UtcNow;
                changed = true;
            }

            if (existing.CompanyId.HasValue)
            {
                long existingCompanyId = existing.CompanyId.Value;
                bool hasCompanyLink = existing.EmployeeCompanies.Any(ec => ec.CompanyId == existingCompanyId)
                    || await db.EmployeeCompanies.AnyAsync(
                        ec => ec.EmployeeId == existing.EmployeeId && ec.CompanyId == existingCompanyId,
                        ct);

                if (!hasCompanyLink)
                {
                    db.EmployeeCompanies.Add(new EmployeeCompanyEntity
                    {
                        EmployeeId = existing.EmployeeId,
                        CompanyId = existingCompanyId,
                        CreatedAt = DateTimeOffset.UtcNow
                    });
                    changed = true;
                }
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
            PasswordHash = PasswordHasher.HashPassword(password),
            FailedLoginAttempts = 0,
            LockedUntil = null,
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
