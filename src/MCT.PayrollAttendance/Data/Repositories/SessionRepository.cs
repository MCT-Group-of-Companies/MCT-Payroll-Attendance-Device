using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data.Entities;

namespace MCT.PayrollAttendance.Data.Repositories;

public interface ISessionRepository
{
    Task<AuthSessionEntity> CreateAsync(AuthSessionEntity session, CancellationToken ct = default);

    Task<AuthSessionEntity?> GetByTokenHashAsync(string tokenHash, CancellationToken ct = default);

    Task<AuthSessionEntity?> GetActiveByTokenHashAsync(string tokenHash, DateTimeOffset now, CancellationToken ct = default);

    Task<bool> RefreshActivityAsync(long sessionId, DateTimeOffset lastActivityAt, DateTimeOffset expiresAt, CancellationToken ct = default);

    Task<bool> RevokeByTokenHashAsync(string tokenHash, DateTimeOffset revokedAt, CancellationToken ct = default);

    Task<int> RevokeAllForEmployeeAsync(long employeeId, DateTimeOffset revokedAt, CancellationToken ct = default);

    Task<bool> DeleteByTokenHashAsync(string tokenHash, CancellationToken ct = default);

    Task<int> DeleteAllForEmployeeAsync(long employeeId, CancellationToken ct = default);

    Task<int> DeleteExpiredOrRevokedAsync(DateTimeOffset now, CancellationToken ct = default);
}

/// <summary>
/// EF Core repository for persisted desktop authentication sessions.
/// </summary>
public sealed class SessionRepository : ISessionRepository
{
    private readonly Func<PayrollDbContext> _contextFactory;

    public SessionRepository(Func<PayrollDbContext>? contextFactory = null)
    {
        _contextFactory = contextFactory ?? DbContextFactory.Create;
    }

    public async Task<AuthSessionEntity> CreateAsync(AuthSessionEntity session, CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        db.AuthSessions.Add(session);
        await db.SaveChangesAsync(ct);
        return session;
    }

    public async Task<AuthSessionEntity?> GetByTokenHashAsync(string tokenHash, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tokenHash))
        {
            return null;
        }

        await using var db = _contextFactory();
        return await db.AuthSessions
            .AsNoTracking()
            .Include(s => s.Employee)
            .FirstOrDefaultAsync(s => s.TokenHash == tokenHash, ct);
    }

    public async Task<AuthSessionEntity?> GetActiveByTokenHashAsync(string tokenHash, DateTimeOffset now, CancellationToken ct = default)
    {
        AuthSessionEntity? session = await GetByTokenHashAsync(tokenHash, ct);
        if (session is null || session.RevokedAt.HasValue || session.ExpiresAt <= now)
        {
            return null;
        }

        return session;
    }

    public async Task<bool> RefreshActivityAsync(
        long sessionId,
        DateTimeOffset lastActivityAt,
        DateTimeOffset expiresAt,
        CancellationToken ct = default)
    {
        await using var db = _contextFactory();

        if (db.Database.IsNpgsql())
        {
            int affected = await db.AuthSessions
                .Where(s => s.SessionId == sessionId
                            && s.RevokedAt == null
                            && s.ExpiresAt > lastActivityAt)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(s => s.LastActivityAt, lastActivityAt)
                    .SetProperty(s => s.ExpiresAt, expiresAt),
                    ct);
            return affected > 0;
        }

        var session = await db.AuthSessions.FirstOrDefaultAsync(s => s.SessionId == sessionId, ct);
        if (session is null || session.RevokedAt.HasValue || session.ExpiresAt <= lastActivityAt)
        {
            return false;
        }

        session.LastActivityAt = lastActivityAt;
        session.ExpiresAt = expiresAt;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> RevokeByTokenHashAsync(string tokenHash, DateTimeOffset revokedAt, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tokenHash))
        {
            return false;
        }

        await using var db = _contextFactory();

        if (db.Database.IsNpgsql())
        {
            int affected = await db.AuthSessions
                .Where(s => s.TokenHash == tokenHash && s.RevokedAt == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(s => s.RevokedAt, revokedAt),
                    ct);
            return affected > 0;
        }

        var session = await db.AuthSessions.FirstOrDefaultAsync(s => s.TokenHash == tokenHash, ct);
        if (session is null || session.RevokedAt.HasValue)
        {
            return false;
        }

        session.RevokedAt = revokedAt;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<int> RevokeAllForEmployeeAsync(long employeeId, DateTimeOffset revokedAt, CancellationToken ct = default)
    {
        await using var db = _contextFactory();

        if (db.Database.IsNpgsql())
        {
            return await db.AuthSessions
                .Where(s => s.EmployeeId == employeeId && s.RevokedAt == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(s => s.RevokedAt, revokedAt),
                    ct);
        }

        List<AuthSessionEntity> activeSessions = await db.AuthSessions
            .Where(s => s.EmployeeId == employeeId && s.RevokedAt == null)
            .ToListAsync(ct);

        if (activeSessions.Count == 0)
        {
            return 0;
        }

        foreach (var session in activeSessions)
        {
            session.RevokedAt = revokedAt;
        }

        await db.SaveChangesAsync(ct);
        return activeSessions.Count;
    }

    public async Task<bool> DeleteByTokenHashAsync(string tokenHash, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tokenHash))
        {
            return false;
        }

        await using var db = _contextFactory();

        if (db.Database.IsNpgsql())
        {
            int affected = await db.AuthSessions
                .Where(s => s.TokenHash == tokenHash)
                .ExecuteDeleteAsync(ct);
            return affected > 0;
        }

        var session = await db.AuthSessions.FirstOrDefaultAsync(s => s.TokenHash == tokenHash, ct);
        if (session is null)
        {
            return false;
        }

        db.AuthSessions.Remove(session);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<int> DeleteAllForEmployeeAsync(long employeeId, CancellationToken ct = default)
    {
        await using var db = _contextFactory();

        if (db.Database.IsNpgsql())
        {
            return await db.AuthSessions
                .Where(s => s.EmployeeId == employeeId)
                .ExecuteDeleteAsync(ct);
        }

        List<AuthSessionEntity> sessions = await db.AuthSessions
            .Where(s => s.EmployeeId == employeeId)
            .ToListAsync(ct);

        if (sessions.Count == 0)
        {
            return 0;
        }

        db.AuthSessions.RemoveRange(sessions);
        await db.SaveChangesAsync(ct);
        return sessions.Count;
    }

    public async Task<int> DeleteExpiredOrRevokedAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        await using var db = _contextFactory();

        if (db.Database.IsNpgsql())
        {
            return await db.AuthSessions
                .Where(s => s.RevokedAt != null || s.ExpiresAt <= now)
                .ExecuteDeleteAsync(ct);
        }

        List<AuthSessionEntity> allSessions = await db.AuthSessions.ToListAsync(ct);
        List<AuthSessionEntity> stale = allSessions
            .Where(s => s.RevokedAt.HasValue || s.ExpiresAt <= now)
            .ToList();

        if (stale.Count == 0)
        {
            return 0;
        }

        db.AuthSessions.RemoveRange(stale);
        await db.SaveChangesAsync(ct);
        return stale.Count;
    }
}
