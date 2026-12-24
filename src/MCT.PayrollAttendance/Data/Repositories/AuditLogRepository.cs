using MCT.PayrollAttendance.Data.Entities;

namespace MCT.PayrollAttendance.Data.Repositories;

public interface IAuditLogRepository
{
    Task WriteAsync(AuditLogEntity entry, CancellationToken ct = default);
}

/// <summary>
/// Append-only EF Core repository for audit_logs entries.
/// </summary>
public sealed class AuditLogRepository : IAuditLogRepository
{
    private readonly Func<PayrollDbContext> _contextFactory;

    public AuditLogRepository(Func<PayrollDbContext>? contextFactory = null)
    {
        _contextFactory = contextFactory ?? DbContextFactory.Create;
    }

    public async Task WriteAsync(AuditLogEntity entry, CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        db.AuditLogs.Add(entry);
        await db.SaveChangesAsync(ct);
    }
}
