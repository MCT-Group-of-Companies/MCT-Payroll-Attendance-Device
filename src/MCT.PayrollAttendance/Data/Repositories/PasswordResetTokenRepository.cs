using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data.Entities;

namespace MCT.PayrollAttendance.Data.Repositories;

public interface IPasswordResetTokenRepository
{
    Task<PasswordResetTokenEntity> CreateAsync(PasswordResetTokenEntity token, CancellationToken ct = default);

    Task<PasswordResetTokenEntity?> GetValidByTokenHashAsync(string tokenHash, DateTimeOffset now, CancellationToken ct = default);

    Task<bool> MarkUsedAsync(long tokenId, DateTimeOffset usedAt, CancellationToken ct = default);

    Task<int> InvalidateActiveForEmployeeAsync(long employeeId, DateTimeOffset now, CancellationToken ct = default);

    Task<int> DeleteAllForEmployeeAsync(long employeeId, CancellationToken ct = default);

    Task<int> DeleteExpiredOrRevokedAsync(DateTimeOffset now, CancellationToken ct = default);
}

/// <summary>
/// EF Core repository for hashed password reset tokens.
/// </summary>
public sealed class PasswordResetTokenRepository : IPasswordResetTokenRepository
{
    private readonly Func<PayrollDbContext> _contextFactory;

    public PasswordResetTokenRepository(Func<PayrollDbContext>? contextFactory = null)
    {
        _contextFactory = contextFactory ?? DbContextFactory.Create;
    }

    public async Task<PasswordResetTokenEntity> CreateAsync(PasswordResetTokenEntity token, CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        db.PasswordResetTokens.Add(token);
        await db.SaveChangesAsync(ct);
        return token;
    }

    public async Task<PasswordResetTokenEntity?> GetValidByTokenHashAsync(string tokenHash, DateTimeOffset now, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tokenHash))
        {
            return null;
        }

        await using var db = _contextFactory();
        PasswordResetTokenEntity? token = await db.PasswordResetTokens
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash, ct);

        if (token is null || token.UsedAt.HasValue || token.RevokedAt.HasValue || token.ExpiresAt <= now)
        {
            return null;
        }

        return token;
    }

    public async Task<bool> MarkUsedAsync(long tokenId, DateTimeOffset usedAt, CancellationToken ct = default)
    {
        await using var db = _contextFactory();

        if (db.Database.IsNpgsql())
        {
            int affected = await db.PasswordResetTokens
                .Where(t => t.TokenId == tokenId
                            && t.UsedAt == null
                            && t.RevokedAt == null
                            && t.ExpiresAt > usedAt)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(t => t.UsedAt, usedAt),
                    ct);
            return affected > 0;
        }

        var token = await db.PasswordResetTokens.FirstOrDefaultAsync(t => t.TokenId == tokenId, ct);
        if (token is null || token.UsedAt.HasValue || token.RevokedAt.HasValue || token.ExpiresAt <= usedAt)
        {
            return false;
        }

        token.UsedAt = usedAt;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<int> InvalidateActiveForEmployeeAsync(long employeeId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var db = _contextFactory();

        if (db.Database.IsNpgsql())
        {
            return await db.PasswordResetTokens
                .Where(t => t.EmployeeId == employeeId
                            && t.UsedAt == null
                            && t.RevokedAt == null
                            && t.ExpiresAt > now)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(t => t.RevokedAt, now),
                    ct);
        }

        List<PasswordResetTokenEntity> activeTokens = await db.PasswordResetTokens
            .Where(t => t.EmployeeId == employeeId && t.UsedAt == null && t.RevokedAt == null)
            .ToListAsync(ct);

        int count = 0;
        foreach (var token in activeTokens)
        {
            if (token.ExpiresAt > now)
            {
                token.RevokedAt = now;
                count++;
            }
        }

        if (count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return count;
    }

    public async Task<int> DeleteAllForEmployeeAsync(long employeeId, CancellationToken ct = default)
    {
        await using var db = _contextFactory();

        if (db.Database.IsNpgsql())
        {
            return await db.PasswordResetTokens
                .Where(t => t.EmployeeId == employeeId)
                .ExecuteDeleteAsync(ct);
        }

        List<PasswordResetTokenEntity> tokens = await db.PasswordResetTokens
            .Where(t => t.EmployeeId == employeeId)
            .ToListAsync(ct);

        if (tokens.Count == 0)
        {
            return 0;
        }

        db.PasswordResetTokens.RemoveRange(tokens);
        await db.SaveChangesAsync(ct);
        return tokens.Count;
    }

    public async Task<int> DeleteExpiredOrRevokedAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        await using var db = _contextFactory();

        if (db.Database.IsNpgsql())
        {
            return await db.PasswordResetTokens
                .Where(t => t.RevokedAt != null || t.UsedAt != null || t.ExpiresAt <= now)
                .ExecuteDeleteAsync(ct);
        }

        List<PasswordResetTokenEntity> allTokens = await db.PasswordResetTokens.ToListAsync(ct);
        List<PasswordResetTokenEntity> stale = allTokens
            .Where(t => t.RevokedAt.HasValue || t.UsedAt.HasValue || t.ExpiresAt <= now)
            .ToList();

        if (stale.Count == 0)
        {
            return 0;
        }

        db.PasswordResetTokens.RemoveRange(stale);
        await db.SaveChangesAsync(ct);
        return stale.Count;
    }
}
