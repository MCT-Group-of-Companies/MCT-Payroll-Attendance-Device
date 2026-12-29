using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Services.Payroll;

/// <summary>One employee's pay in an approved or released payroll, with the details saved at approval.</summary>
public sealed record Payslip(
    long DetailId,
    string Id,
    PayslipDetails Details,
    PayrollPeriod Period,
    bool IsReleased,
    DateTimeOffset? ApprovedAt,
    PayrollResult Pay)
{
    /// <summary>For screens and the PDF.</summary>
    public string Status => IsReleased ? "Released" : "Draft";

    public static Payslip From(PayrollSheet sheet, PayrollRow row) => new(
        row.DetailId ?? throw new InvalidOperationException("An open payroll has no payslips."),
        sheet.PayslipId(row),
        row.Saved ?? throw new InvalidOperationException("An open payroll has no payslips."),
        sheet.Period,
        sheet.State == PayrollState.Released,
        sheet.ApprovedAt,
        row.Pay);

    /// <summary>Every payslip of a payroll by employee name, then code. An open payroll has none.</summary>
    public static List<Payslip> AllOf(PayrollSheet? sheet) => sheet is null || sheet.State == PayrollState.Open
        ? []
        : InOrder(sheet.Rows.Select(r => From(sheet, r)));

    public static List<Payslip> InOrder(IEnumerable<Payslip> slips) => slips
        .OrderBy(s => s.Details.EmployeeName, StringComparer.OrdinalIgnoreCase)
        .ThenBy(s => s.Details.EmployeeCode, StringComparer.OrdinalIgnoreCase)
        .ToList();
}

/// <summary>One line of the payslip history.</summary>
public sealed record PayslipRow(
    long DetailId, string Id, string EmployeeCode, string EmployeeName, PayrollPeriod Period, decimal NetPay, string Status);

/// <summary>Years holds every year that has payslips, newest first, whatever the filters are.</summary>
public sealed record PayslipSearchResult(PagedResult<PayslipRow> Page, IReadOnlyList<int> Years);

public enum PayslipOutputKind
{
    Download,
    Print
}

public static class PayslipFormats
{
    public const string Pdf = "PDF";
    public const string Csv = "CSV";
    public const string SummaryCsv = "SUMMARY_CSV";
    public const string Printer = "PRINTER";
}

/// <summary>Payslips read from the database just now, and the audit entry already saved for them.</summary>
public sealed record PayslipOutput(IReadOnlyList<Payslip> Slips, long AuditId);

public interface IPayslipService
{
    /// <summary>Approved and released payslips of a company, newest first. The text matches a name, a code, or the start of a payslip ID.</summary>
    Task<ServiceResult<PayslipSearchResult>> SearchAsync(
        string? sessionToken,
        long companyId,
        string? text = null,
        int? year = null,
        bool? released = null,
        int page = 1,
        int pageSize = 10,
        CancellationToken ct = default);

    Task<ServiceResult<Payslip>> GetAsync(string? sessionToken, long companyId, long detailId, CancellationToken ct = default);

    /// <summary>
    /// The only way to get payslips for a file or a printer. Reads them again and saves the audit entry first. Refuses all of them
    /// when one is gone or the payroll was reopened after <paramref name="shownApprovedAt"/>.
    /// </summary>
    Task<ServiceResult<PayslipOutput>> BeginOutputAsync(
        string? sessionToken,
        long companyId,
        IReadOnlyCollection<long> detailIds,
        DateTimeOffset? shownApprovedAt,
        PayslipOutputKind kind,
        string format,
        CancellationToken ct = default);

    /// <summary>Adds an audit entry saying that a started download or print did not finish.</summary>
    Task<ServiceResult<bool>> RecordOutputFailedAsync(
        string? sessionToken, long companyId, long auditId, string reason, CancellationToken ct = default);
}

public sealed class PayslipService(
    IAuthorizationService authorization,
    Func<PayrollDbContext>? contextFactory = null,
    TimeProvider? timeProvider = null) : IPayslipService
{
    public const string AuditModule = "PAYSLIP";
    private const string FailedSuffix = "_FAILED";
    private const string Released = "DISTRIBUTED";
    private const string ReloadMessage = "This payroll was reopened after the page loaded, so its payslips may be different now. Nothing was produced. Reload the page and try again.";

    private readonly Func<PayrollDbContext> _contextFactory = contextFactory ?? DbContextFactory.Create;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<ServiceResult<PayslipSearchResult>> SearchAsync(
        string? sessionToken,
        long companyId,
        string? text = null,
        int? year = null,
        bool? released = null,
        int page = 1,
        int pageSize = 10,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<PayslipSearchResult>.FromAuthorizationFailure(auth);
        }

        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        await using var db = _contextFactory();
        List<int> years = await db.Payrolls
            .Where(p => p.CompanyId == companyId && PayrollPeriodStore.LockedStatuses.Contains(p.Status) && p.Details.Any())
            .Select(p => (int)p.PayrollPeriod.PeriodYear)
            .Distinct()
            .OrderByDescending(y => y)
            .ToListAsync(ct);

        IQueryable<PayrollDetailEntity> query = db.PayrollDetails.Where(d =>
            d.Payroll.CompanyId == companyId && PayrollPeriodStore.LockedStatuses.Contains(d.Payroll.Status));
        if (year is { } y)
        {
            query = query.Where(d => d.Payroll.PayrollPeriod.PeriodYear == y);
        }
        if (released is { } isReleased)
        {
            query = query.Where(d => (d.Payroll.Status == Released) == isReleased);
        }
        query = Matching(query, text);

        int total = await query.CountAsync(ct);
        List<long> ids = await query
            .OrderByDescending(d => d.Payroll.PayrollPeriod.StartDate)
            .ThenBy(d => (d.EmployeeNameSnapshot ?? d.Employee.EmployeeName).ToLower())
            .ThenBy(d => d.PayrollDetailId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(d => d.PayrollDetailId)
            .ToListAsync(ct);
        Dictionary<long, Payslip> slips = (await LoadAsync(db, companyId, ids, ct)).ToDictionary(l => l.Slip.DetailId, l => l.Slip);

        List<PayslipRow> rows = ids.Where(slips.ContainsKey).Select(id => slips[id]).Select(s => new PayslipRow(
            s.DetailId, s.Id, s.Details.EmployeeCode, s.Details.EmployeeName, s.Period, s.Pay.NetPay, s.Status)).ToList();
        return ServiceResult<PayslipSearchResult>.Ok(
            new PayslipSearchResult(new PagedResult<PayslipRow>(rows, total, page, pageSize), years), auth);
    }

    public async Task<ServiceResult<Payslip>> GetAsync(string? sessionToken, long companyId, long detailId, CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<Payslip>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        Loaded? found = (await LoadAsync(db, companyId, [detailId], ct)).SingleOrDefault();
        return found switch
        {
            null => ServiceResult<Payslip>.Fail(ServiceErrorCode.NotFound, "This payslip was not found.", auth),
            { IsLocked: false } => ServiceResult<Payslip>.Fail(
                ServiceErrorCode.Conflict, "This payroll was reopened, so it has no payslips now. Reload the page.", auth),
            _ => ServiceResult<Payslip>.Ok(found.Slip, auth)
        };
    }

    public async Task<ServiceResult<PayslipOutput>> BeginOutputAsync(
        string? sessionToken,
        long companyId,
        IReadOnlyCollection<long> detailIds,
        DateTimeOffset? shownApprovedAt,
        PayslipOutputKind kind,
        string format,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<PayslipOutput>.FromAuthorizationFailure(auth);
        }

        List<long> ids = detailIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return ServiceResult<PayslipOutput>.Fail(ServiceErrorCode.ValidationError, "Select at least one payslip.", auth);
        }

        await using var db = _contextFactory();
        try
        {
            // Serializable, so a payroll reopened while this reads cannot give half old and half new payslips.
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            List<Loaded> loaded = await LoadAsync(db, companyId, ids, ct);
            if (loaded.Count != ids.Count)
            {
                return ServiceResult<PayslipOutput>.Fail(
                    ServiceErrorCode.NotFound, "A selected payslip no longer exists. Nothing was produced. Reload the page and try again.", auth);
            }
            if (loaded.Select(l => l.PayrollId).Distinct().Count() > 1)
            {
                return ServiceResult<PayslipOutput>.Fail(ServiceErrorCode.ValidationError, "Choose payslips of one cutoff only.", auth);
            }
            if (loaded.Any(l => !l.IsLocked || l.Slip.ApprovedAt != shownApprovedAt))
            {
                return ServiceResult<PayslipOutput>.Fail(ServiceErrorCode.Conflict, ReloadMessage, auth);
            }

            List<Payslip> slips = Payslip.InOrder(loaded.Select(l => l.Slip));
            AuditLogEntity entry = AddAudit(db, auth, companyId, ActionOf(kind), loaded[0].PayrollId, new
            {
                payslip_ids = slips.Select(s => s.Id),
                count = slips.Count,
                format,
                state = slips[0].IsReleased ? "RELEASED" : "DRAFT"
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return ServiceResult<PayslipOutput>.Ok(new PayslipOutput(slips, entry.AuditId), auth);
        }
        catch (Exception ex) when (ConcurrentWrite.IsConflict(ex))
        {
            return ServiceResult<PayslipOutput>.Fail(ServiceErrorCode.Conflict, ReloadMessage, auth);
        }
        catch (DbUpdateException)
        {
            return ServiceResult<PayslipOutput>.Fail(
                ServiceErrorCode.Conflict, "The audit entry could not be saved, so nothing was produced. Try again.", auth);
        }
    }

    public async Task<ServiceResult<bool>> RecordOutputFailedAsync(
        string? sessionToken, long companyId, long auditId, string reason, CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }

        string[] started = [ActionOf(PayslipOutputKind.Download), ActionOf(PayslipOutputKind.Print)];
        long actorId = auth.Actor.EmployeeId;
        await using var db = _contextFactory();
        AuditLogEntity? first = await db.AuditLogs.AsNoTracking().FirstOrDefaultAsync(a => a.AuditId == auditId
            && a.CompanyId == companyId && a.EmployeeId == actorId && a.Module == AuditModule && started.Contains(a.Action), ct);
        if (first is null)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.NotFound, "The audit entry of this download or print was not found.", auth);
        }

        AddAudit(db, auth, companyId, first.Action + FailedSuffix, first.RecordId, new { first_audit_id = auditId, reason });
        await db.SaveChangesAsync(ct);
        return ServiceResult<bool>.Ok(true, auth);
    }

    private sealed record Loaded(long PayrollId, bool IsLocked, Payslip Slip);

    /// <summary>Rows of this company only, in no set order. IsLocked is false when the payroll is open again.</summary>
    private static async Task<List<Loaded>> LoadAsync(
        PayrollDbContext db, long companyId, IReadOnlyCollection<long> detailIds, CancellationToken ct)
    {
        List<PayrollDetailEntity> details = await db.PayrollDetails
            .AsNoTracking()
            .AsSplitQuery()
            .Include(d => d.Payroll).ThenInclude(p => p.PayrollPeriod)
            .Include(d => d.Payroll).ThenInclude(p => p.Company)
            .Include(d => d.Employee).ThenInclude(e => e.Salary)
            .Include(d => d.Items).ThenInclude(i => i.ItemType)
            .Include(d => d.Items).ThenInclude(i => i.Schedule)
            .Where(d => detailIds.Contains(d.PayrollDetailId) && d.Payroll.CompanyId == companyId)
            .OrderBy(d => d.PayrollDetailId)
            .ToListAsync(ct);
        return details.Select(d =>
        {
            PayrollSheet sheet = PayrollRunService.ToSheet(d.Payroll, [d]);
            return new Loaded(d.PayrollId, PayrollPeriodStore.LockedStatuses.Contains(d.Payroll.Status), Payslip.From(sheet, sheet.Rows[0]));
        }).ToList();
    }

    private static IQueryable<PayrollDetailEntity> Matching(IQueryable<PayrollDetailEntity> query, string? text)
    {
        string q = (text ?? string.Empty).Trim().ToLowerInvariant();
        if (q.Length == 0)
        {
            return query;
        }
        if (PayslipIdQuery.Parse(q) is not { } id)
        {
            return query.Where(d => (d.EmployeeNameSnapshot ?? d.Employee.EmployeeName).ToLower().Contains(q)
                || (d.EmployeeCodeSnapshot ?? d.Employee.EmployeeCode).ToLower().Contains(q));
        }

        return query.Where(d => (d.EmployeeNameSnapshot ?? d.Employee.EmployeeName).ToLower().Contains(q)
            || (d.EmployeeCodeSnapshot ?? d.Employee.EmployeeCode).ToLower().Contains(q)
            || (d.Payroll.PayrollPeriod.PeriodYear >= id.YearFrom && d.Payroll.PayrollPeriod.PeriodYear <= id.YearTo
                && d.Payroll.PayrollPeriod.PeriodMonth >= id.MonthFrom && d.Payroll.PayrollPeriod.PeriodMonth <= id.MonthTo
                && d.Payroll.PayrollPeriod.Cutoff >= id.CutoffFrom && d.Payroll.PayrollPeriod.Cutoff <= id.CutoffTo
                && (d.EmployeeCodeSnapshot ?? d.Employee.EmployeeCode).ToLower().StartsWith(id.Code)));
    }

    private Task<AuthorizationResult> AuthorizeAsync(string? sessionToken, long companyId, CancellationToken ct) =>
        authorization.AuthorizeAsync(sessionToken, Permission.ManagePayslips, targetCompanyId: companyId, ct: ct);

    private static string ActionOf(PayslipOutputKind kind) => kind == PayslipOutputKind.Print ? "PRINT_PAYSLIP" : "DOWNLOAD_PAYSLIP";

    private AuditLogEntity AddAudit(
        PayrollDbContext db, AuthorizationResult auth, long companyId, string action, long? payrollId, object newValues)
    {
        var entry = new AuditLogEntity
        {
            EmployeeId = auth.Actor!.EmployeeId,
            CompanyId = companyId,
            Module = AuditModule,
            Action = action,
            TableName = "payrolls",
            RecordId = payrollId,
            NewValues = JsonSerializer.Serialize(newValues),
            CreatedAt = _timeProvider.GetUtcNow()
        };
        db.AuditLogs.Add(entry);
        return entry;
    }
}

/// <summary>
/// A payslip ID, or the start of one, as search limits. The period is read by position, because employee codes may contain hyphens.
/// </summary>
internal sealed record PayslipIdQuery(int YearFrom, int YearTo, int MonthFrom, int MonthTo, int CutoffFrom, int CutoffTo, string Code)
{
    private const string Prefix = "ps-";

    /// <summary>Takes lowercase text. Null when it cannot be the start of a payslip ID.</summary>
    public static PayslipIdQuery? Parse(string text)
    {
        if (!text.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        string rest = text[Prefix.Length..];
        string year = rest[..Math.Min(4, rest.Length)];
        if (Range(year, 4) is not { } years)
        {
            return null;
        }
        PayslipIdQuery query = new(years.From, years.To, 0, 99, 0, 9, string.Empty);
        if (rest.Length <= 4)
        {
            return query;
        }

        string month = rest[5..Math.Min(7, rest.Length)];
        if (rest[4] != '-' || Range(month, 2) is not { } months)
        {
            return null;
        }
        query = query with { MonthFrom = months.From, MonthTo = months.To };
        if (rest.Length <= 7)
        {
            return query;
        }

        rest = rest[7..];
        if (rest[0] is 'a' or 'b')
        {
            int cutoff = rest[0] == 'a' ? 1 : 2;
            query = query with { CutoffFrom = cutoff, CutoffTo = cutoff };
            rest = rest[1..];
        }
        return rest.Length == 0 ? query
            : rest[0] == '-' ? query with { Code = rest[1..] }
            : null;
    }

    /// <summary>The numbers that start with these digits: "20" of four digits is 2000 to 2099.</summary>
    private static (int From, int To)? Range(string digits, int length)
    {
        if (!digits.All(char.IsAsciiDigit))
        {
            return null;
        }
        int size = (int)Math.Pow(10, length - digits.Length);
        int from = digits.Length == 0 ? 0 : int.Parse(digits) * size;
        return (from, from + size - 1);
    }
}
