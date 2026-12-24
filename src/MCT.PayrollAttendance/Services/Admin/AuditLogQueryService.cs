using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Services.Admin;

public sealed record AuditLogDto(
    long AuditId,
    long? EmployeeId,
    string ActorName,
    long? CompanyId,
    string CompanyName,
    string Module,
    string Action,
    string TableName,
    long? RecordId,
    string? OldValues,
    string? NewValues,
    DateTimeOffset CreatedAt);

public sealed record AuditLogQueryFilter(
    string? Module = null,
    string? Action = null,
    long? CompanyId = null,
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    int Page = 1,
    int PageSize = 50);

public interface IAuditLogQueryService
{
    Task<ServiceResult<PagedResult<AuditLogDto>>> QueryAsync(
        string? sessionToken,
        AuditLogQueryFilter filter,
        CancellationToken ct = default);
}

public sealed class AuditLogQueryService : IAuditLogQueryService
{
    private readonly IAuthorizationService _authorizationService;
    private readonly Func<PayrollDbContext> _contextFactory;

    public AuditLogQueryService(
        IAuthorizationService authorizationService,
        Func<PayrollDbContext>? contextFactory = null)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _contextFactory = contextFactory ?? DbContextFactory.Create;
    }

    public async Task<ServiceResult<PagedResult<AuditLogDto>>> QueryAsync(
        string? sessionToken,
        AuditLogQueryFilter filter,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ViewAuditLogs,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<PagedResult<AuditLogDto>>.FromAuthorizationFailure(auth);
        }

        int page = Math.Max(1, filter.Page);
        int pageSize = Math.Clamp(filter.PageSize, 1, 200);

        await using var db = _contextFactory();
        var query = db.AuditLogs
            .AsNoTracking()
            .Include(a => a.Employee)
            .Include(a => a.Company)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(filter.Module))
        {
            string mod = filter.Module.Trim().ToUpperInvariant();
            query = query.Where(a => a.Module.ToUpper() == mod);
        }

        if (!string.IsNullOrWhiteSpace(filter.Action))
        {
            string act = filter.Action.Trim().ToUpperInvariant();
            query = query.Where(a => a.Action.ToUpper() == act);
        }

        if (filter.CompanyId.HasValue)
        {
            query = query.Where(a => a.CompanyId == filter.CompanyId.Value);
        }

        if (filter.FromUtc.HasValue)
        {
            query = query.Where(a => a.CreatedAt >= filter.FromUtc.Value);
        }

        if (filter.ToUtc.HasValue)
        {
            query = query.Where(a => a.CreatedAt <= filter.ToUtc.Value);
        }

        int totalCount = await query.CountAsync(ct);

        // Fetch ordered page; order by AuditId descending (matches chronological insert order and works in both PostgreSQL and SQLite).
        var items = await query
            .OrderByDescending(a => a.AuditId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new AuditLogDto(
                a.AuditId,
                a.EmployeeId,
                a.Employee != null ? a.Employee.EmployeeName : "(Deleted / System)",
                a.CompanyId,
                a.Company != null ? a.Company.CompanyName : "(Global / Deleted)",
                a.Module,
                a.Action,
                a.TableName,
                a.RecordId,
                a.OldValues,
                a.NewValues,
                a.CreatedAt))
            .ToListAsync(ct);

        return ServiceResult<PagedResult<AuditLogDto>>.Ok(
            new PagedResult<AuditLogDto>(items, totalCount, page, pageSize),
            auth);
    }
}
