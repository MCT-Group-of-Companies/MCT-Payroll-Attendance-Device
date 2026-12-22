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
    /// Ensures the initial admin user exists in the database (idempotent by username or email).
    /// </summary>
    public static async Task<UserEntity> SeedAdminAsync(
        string username,
        string fullName,
        string email,
        string password,
        Func<PayrollDbContext>? contextFactory = null,
        CancellationToken ct = default)
    {
        contextFactory ??= DbContextFactory.Create;
        await using var db = contextFactory();

        string normalizedUsername = username.Trim();
        string normalizedEmail = email.Trim();

        var existing = await db.Users.FirstOrDefaultAsync(
            u => u.Username == normalizedUsername || u.Email == normalizedEmail,
            ct);

        if (existing is not null)
        {
            return existing;
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        var admin = new UserEntity
        {
            Username = normalizedUsername,
            FullName = fullName.Trim(),
            Email = normalizedEmail,
            PasswordHash = AuthRepository.HashPassword(password),
            IsAdmin = true,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };

        db.Users.Add(admin);
        await db.SaveChangesAsync(ct);
        return admin;
    }
}
