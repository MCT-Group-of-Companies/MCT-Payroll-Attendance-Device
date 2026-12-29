using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Operations;

namespace MCT.PayrollAttendance.Services.Payroll;

public enum PayrollState
{
    /// <summary>Not final: pay is recomputed from current attendance and rules every time it is opened.</summary>
    Open,

    /// <summary>Saved and frozen; can still be reopened.</summary>
    Approved,

    /// <summary>Payslips are out. Can never change.</summary>
    Released
}

/// <summary>Problem stops approval; Note is only shown. Several of either are joined in one text.</summary>
public sealed record PayrollRow(EmployeeRecord Employee, PayrollResult Pay, PayrollAdjustments Edits, string? Problem = null, string? Note = null)
{
    public bool HasNoAttendance { get; init; }

    /// <summary>The saved row this came from. Null while the payroll is open.</summary>
    public long? DetailId { get; init; }

    /// <summary>What the payslip prints, as saved at approval. <see cref="Employee"/> is the record as it is today.</summary>
    public PayslipDetails? Saved { get; init; }

    public bool IsEdited => Edits != PayrollAdjustments.None;
}

/// <summary>The employee and company details printed on a payslip.</summary>
public sealed record PayslipDetails(string EmployeeCode, string EmployeeName, string CompanyName, string Shift);

/// <summary>Something the Supervisor must read and confirm before approving. The audit log keeps the code, not the name.</summary>
public sealed record PayrollWarning(string Code, string Message, string? EmployeeCode = null, decimal? Amount = null);

public sealed record PayrollSheet(PayrollPeriod Period, PayrollState State, IReadOnlyList<PayrollRow> Rows)
{
    /// <summary>Always empty for a payroll that is approved or released.</summary>
    public IReadOnlyList<PayrollWarning> Warnings { get; init; } = [];

    /// <summary>Computes a row with other edits, without saving. Null when the payroll is final.</summary>
    public Func<PayrollRow, PayrollAdjustments, PayrollResult>? Preview { get; init; }

    /// <summary>Changes when the payroll is approved again. Null while it is open.</summary>
    public DateTimeOffset? ApprovedAt { get; init; }

    public string PayslipId(PayrollRow row) => $"PS-{Period.Code}-{row.Saved?.EmployeeCode ?? row.Employee.EmployeeId}";
}

public sealed record ThirteenthMonthRow(string EmployeeCode, string EmployeeName, int Cutoffs, decimal BasicEarned, decimal Amount);

/// <summary>CutoffsCovered counts the year's approved payrolls; fewer than 24 means the amounts are not yet for a full year.</summary>
public sealed record ThirteenthMonthReport(int Year, int CutoffsCovered, IReadOnlyList<ThirteenthMonthRow> Rows);

public interface IPayrollRunService
{
    /// <summary>The current cutoff and the ones before it, newest first.</summary>
    Task<ServiceResult<IReadOnlyList<PayrollPeriod>>> ListPeriodsAsync(string? sessionToken, long companyId, CancellationToken ct = default);

    /// <summary>One cutoff's payroll. A null start date means the current cutoff.</summary>
    Task<ServiceResult<PayrollSheet>> GetAsync(string? sessionToken, long companyId, DateOnly? periodStart = null, CancellationToken ct = default);

    Task<ServiceResult<bool>> SaveEditsAsync(
        string? sessionToken, long companyId, DateOnly periodStart, long employeeId, PayrollAdjustments edits, CancellationToken ct = default);

    /// <summary>
    /// Computes the payroll again from current data and saves it. Refused when it differs from <paramref name="shown"/>, the sheet
    /// the Supervisor was looking at, or when the sheet has warnings that were not confirmed.
    /// </summary>
    Task<ServiceResult<PayrollSheet>> ApproveAsync(
        string? sessionToken,
        long companyId,
        DateOnly periodStart,
        bool warningsConfirmed = false,
        PayrollSheet? shown = null,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> ReopenAsync(string? sessionToken, long companyId, DateOnly periodStart, CancellationToken ct = default);

    /// <summary>Releases every payslip of an approved payroll, records loan payments, and locks the payroll for good.</summary>
    Task<ServiceResult<bool>> ReleaseAsync(string? sessionToken, long companyId, DateOnly periodStart, CancellationToken ct = default);

    /// <summary>Approved and released payrolls of one employee, newest first. Each sheet holds only that employee's row.</summary>
    Task<ServiceResult<IReadOnlyList<PayrollSheet>>> ListForEmployeeAsync(string? sessionToken, long companyId, long employeeId, CancellationToken ct = default);

    /// <summary>13th month pay: basic pay earned in the year's approved payrolls, divided by 12.</summary>
    Task<ServiceResult<ThirteenthMonthReport>> GetThirteenthMonthAsync(string? sessionToken, long companyId, int year, CancellationToken ct = default);
}

public sealed class PayrollRunService(
    IAuthorizationService authorization,
    IPayrollComputationService computation,
    Func<PayrollDbContext>? contextFactory = null,
    TimeProvider? timeProvider = null) : IPayrollRunService
{
    public const string AuditModulePayroll = "PAYROLL";
    public const int PeriodCount = 24;

    private readonly Func<PayrollDbContext> _contextFactory = contextFactory ?? DbContextFactory.Create;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    private DateOnly Today => DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);

    public async Task<ServiceResult<IReadOnlyList<PayrollPeriod>>> ListPeriodsAsync(
        string? sessionToken,
        long companyId,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<IReadOnlyList<PayrollPeriod>>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        var periods = new List<PayrollPeriod>();
        DateOnly date = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        for (int i = 0; i < PeriodCount; i++)
        {
            periods.Add(PaySchedule.ForDate(date, history));
            date = periods[^1].Start.AddDays(-1);
        }

        // An approved payroll keeps the payday it was approved with.
        Dictionary<DateOnly, DateOnly> paydays = await db.Payrolls
            .Where(p => p.CompanyId == companyId && PayrollPeriodStore.LockedStatuses.Contains(p.Status))
            .Select(p => new { p.PayrollPeriod.StartDate, p.PayrollPeriod.PayDate })
            .ToDictionaryAsync(p => p.StartDate, p => p.PayDate, ct);
        periods = periods.Select(p => paydays.TryGetValue(p.Start, out DateOnly payday) ? p with { PayDate = payday } : p).ToList();
        return ServiceResult<IReadOnlyList<PayrollPeriod>>.Ok(periods, auth);
    }

    public async Task<ServiceResult<PayrollSheet>> GetAsync(
        string? sessionToken,
        long companyId,
        DateOnly? periodStart = null,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<PayrollSheet>.FromAuthorizationFailure(auth);
        }

        DateOnly start;
        await using (var db = _contextFactory())
        {
            start = periodStart ?? PaySchedule.ForDate(
                DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime),
                await SettingHistory.LoadAsync(db, companyId, ct)).Start;
            PayrollEntity? saved = await SavedPayrolls(db, companyId)
                .FirstOrDefaultAsync(p => p.PayrollPeriod.StartDate == start && PayrollPeriodStore.LockedStatuses.Contains(p.Status), ct);
            if (saved is not null)
            {
                return ServiceResult<PayrollSheet>.Ok(ToSheet(saved, saved.Details), auth);
            }
        }

        var open = await LoadOpenAsync(sessionToken, companyId, start, ct);
        return open.IsSuccess && open.Data is not null
            ? ServiceResult<PayrollSheet>.Ok(open.Data.Sheet, open.Authorization)
            : ServiceResult<PayrollSheet>.Fail(open.ErrorCode, open.Message, open.Authorization);
    }

    public async Task<ServiceResult<bool>> SaveEditsAsync(
        string? sessionToken,
        long companyId,
        DateOnly periodStart,
        long employeeId,
        PayrollAdjustments edits,
        CancellationToken ct = default)
    {
        const decimal max = 10_000_000m;
        if (edits.OvertimePay is < 0m or > max
            || edits.AttendanceDeduction is < 0m or > max
            || edits.Bonus is < 0m or > max
            || edits.AdvanceDays is < 0 or > 31)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.ValidationError, "Amounts cannot be negative and advance days must be from 0 to 31.");
        }

        edits = edits with { Remarks = (edits.Remarks ?? string.Empty).Trim() };
        var open = await LoadOpenAsync(sessionToken, companyId, periodStart, ct);
        if (!open.IsSuccess || open.Data is null)
        {
            return ServiceResult<bool>.Fail(open.ErrorCode, open.Message, open.Authorization);
        }

        (PayrollSheet sheet, PayrollRules rules, PayrollRun run) = open.Data;
        PayrollRow? row = sheet.Rows.FirstOrDefault(r => r.Employee.DatabaseId == employeeId);
        if (row is null)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.NotFound, "This employee is not in the payroll.");
        }

        return await WriteAsync(open.Authorization!, companyId, sheet.Period, async (db, payroll, now) =>
        {
            PayrollDetailEntity? detail = await db.PayrollDetails
                .FirstOrDefaultAsync(d => d.PayrollId == payroll.PayrollId && d.EmployeeId == employeeId, ct);
            if (detail is null)
            {
                detail = new PayrollDetailEntity { PayrollId = payroll.PayrollId, EmployeeId = employeeId, CreatedAt = now };
                db.PayrollDetails.Add(detail);
            }
            Fill(detail, run.Compute(row.Employee, rules, edits), edits, now);
            AddAudit(db, open.Authorization!, companyId, "UPDATE", payroll.PayrollId, now,
                new { period = sheet.Period.Label, employee_code = row.Employee.EmployeeId, edits },
                new { period = sheet.Period.Label, employee_code = row.Employee.EmployeeId, edits = row.Edits });
            return null;
        }, ct);
    }

    public async Task<ServiceResult<PayrollSheet>> ApproveAsync(
        string? sessionToken,
        long companyId,
        DateOnly periodStart,
        bool warningsConfirmed = false,
        PayrollSheet? shown = null,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<PayrollSheet>.FromAuthorizationFailure(auth);
        }

        // Everything is read in the transaction that saves it, so a setting, loan, or first cutoff changed at the same
        // moment makes one of the two fail instead of leaving old amounts in an approved payroll.
        PayrollSheet? approved = null;
        var saved = await InTransactionAsync(auth, async (db, now) =>
        {
            var loaded = await PayrollComputationService.LoadRunAsync(db, companyId, periodStart, Today, ct);
            var open = loaded.Data is null
                ? ServiceResult<OpenPayroll>.Fail(loaded.ErrorCode, loaded.Message)
                : await BuildOpenAsync(db, companyId, loaded.Data, auth, ct);
            if (open.Data is null)
            {
                return new Refusal(open.ErrorCode, open.Message);
            }

            (PayrollSheet sheet, PayrollRules rules, _) = open.Data;
            if (shown is not null && !IsSame(shown, sheet))
            {
                return "Something changed after this payroll was opened, so the amounts are different now. Nothing was approved. Reload, check the amounts, and approve again.";
            }
            if (Blocker(sheet, rules, warningsConfirmed) is { } refusal)
            {
                return refusal;
            }

            (PayrollEntity? payroll, Refusal? locked) = await OpenRowAsync(db, auth, companyId, sheet.Period, now, ct);
            if (payroll is null)
            {
                return locked;
            }
            IReadOnlyList<PayrollRow> rows = await WriteDetailsAsync(db, payroll, sheet, now, ct);

            payroll.TotalEmployees = sheet.Rows.Count;
            payroll.TotalGrossSalary = sheet.Rows.Sum(r => r.Pay.GrossPay);
            payroll.TotalDeductions = sheet.Rows.Sum(r => r.Pay.TotalDeductions);
            payroll.TotalNetSalary = sheet.Rows.Sum(r => r.Pay.NetPay);
            payroll.TotalEmployerContribution = sheet.Rows.Sum(r => r.Pay.EmployerContributions);
            payroll.Status = "FOR_REVIEW";
            payroll.SubmittedAt = now;
            await db.SaveChangesAsync(ct);

            payroll.Status = "APPROVED";
            payroll.ApprovedBy = auth.Actor!.EmployeeId;
            // PostgreSQL keeps microseconds; a finer time here would not match the saved one.
            payroll.ApprovedAt = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
            AddAudit(db, auth, companyId, "APPROVE", payroll.PayrollId, now, new
            {
                period = sheet.Period.Label,
                employee_count = payroll.TotalEmployees,
                total_net_pay = payroll.TotalNetSalary,
                confirmed_warnings = sheet.Warnings.Select(w => new { code = w.Code, employee_code = w.EmployeeCode, amount = w.Amount })
            });
            approved = sheet with { State = PayrollState.Approved, Rows = rows, ApprovedAt = payroll.ApprovedAt, Preview = null, Warnings = [] };
            return null;
        }, ct);

        return saved.IsSuccess && approved is not null
            ? ServiceResult<PayrollSheet>.Ok(approved, saved.Authorization)
            : ServiceResult<PayrollSheet>.Fail(saved.ErrorCode, saved.Message, saved.Authorization);
    }

    /// <summary>Why this sheet cannot be approved, or null.</summary>
    private static Refusal? Blocker(PayrollSheet sheet, PayrollRules rules, bool warningsConfirmed)
    {
        if (sheet.Rows.Count == 0)
        {
            return new Refusal(ServiceErrorCode.ValidationError, "There are no active employees to pay.");
        }
        if (sheet.Period.Cutoff == 1 && rules.OtherCutoff is { State: OtherCutoffState.Approved } second)
        {
            return $"Tax for this month was already computed in {second.Period.Label}. Reopen that payroll first, then approve this one.";
        }

        List<PayrollRow> problems = sheet.Rows.Where(r => r.Problem is not null).ToList();
        if (problems.Count > 0)
        {
            string more = problems.Count > 5 ? $"\n…and {problems.Count - 5} more." : string.Empty;
            return new Refusal(
                ServiceErrorCode.ValidationError,
                "Fix these before approving:\n" + string.Join("\n", problems.Take(5).Select(r => $"• {r.Employee.FullName}: {r.Problem}")) + more);
        }
        return sheet.Warnings.Count > 0 && !warningsConfirmed
            ? new Refusal(
                ServiceErrorCode.ValidationError,
                "Read and confirm these first:\n" + string.Join("\n", sheet.Warnings.Select(w => $"• {w.Message}")))
            : null;
    }

    /// <summary>True when both sheets pay the same people the same amounts and ask to confirm the same warnings.</summary>
    private static bool IsSame(PayrollSheet a, PayrollSheet b) =>
        a.Period == b.Period
        && a.Rows.Count == b.Rows.Count
        && a.Warnings.SequenceEqual(b.Warnings)
        && a.Rows.OrderBy(r => r.Employee.DatabaseId).Zip(b.Rows.OrderBy(r => r.Employee.DatabaseId)).All(pair =>
            pair.First.Employee.DatabaseId == pair.Second.Employee.DatabaseId
            && pair.First.Edits == pair.Second.Edits
            && pair.First.Pay.BasicEarned == pair.Second.Pay.BasicEarned
            && pair.First.Pay.TaxableIncome == pair.Second.Pay.TaxableIncome
            && pair.First.Pay.Lines.SequenceEqual(pair.Second.Pay.Lines));

    public async Task<ServiceResult<bool>> ReopenAsync(
        string? sessionToken,
        long companyId,
        DateOnly periodStart,
        CancellationToken ct = default) =>
        await ChangeApprovedAsync(sessionToken, companyId, periodStart, async (db, payroll, auth, now) =>
        {
            if (await WhyNotReopenAsync(db, payroll, ct) is { } reason)
            {
                return reason;
            }

            await ReopenApprovedPayrollInTransactionAsync(
                db,
                payroll,
                auth.Actor!.EmployeeId,
                companyId,
                AuditModulePayroll,
                "REOPEN",
                new { period_start = periodStart },
                now,
                ct);
            return null;
        }, ct);

    public async Task<ServiceResult<bool>> ReleaseAsync(
        string? sessionToken,
        long companyId,
        DateOnly periodStart,
        CancellationToken ct = default) =>
        await ChangeApprovedAsync(sessionToken, companyId, periodStart, async (db, payroll, auth, now) =>
        {
            var period = new PayrollPeriod(
                payroll.PayrollPeriod.StartDate,
                payroll.PayrollPeriod.EndDate,
                payroll.PayrollPeriod.PayDate,
                payroll.PayrollPeriod.Cutoff);
            int unconfirmedCount = await AttendanceUnconfirmedHelper.CountUnconfirmedAttendanceAsync(db, companyId, period, ct);
            if (unconfirmedCount > 0)
            {
                return $"Cannot release payslips while {unconfirmedCount} unconfirmed attendance day(s) remain in {period.Label}. Confirm actual punches or declare projected attendance first.";
            }

            // The database freezes schedules once the payroll is released, so payments are recorded first.
            foreach (DeductionScheduleEntity schedule in await SchedulesOfAsync(db, payroll.PayrollId, ct))
            {
                schedule.Status = "DEDUCTED";
                schedule.UpdatedAt = now;
                schedule.Deduction.Balance -= schedule.Amount;
                schedule.Deduction.UpdatedAt = now;
                if (schedule.Deduction.Balance <= 0m)
                {
                    schedule.Deduction.Status = "PAID";
                }
            }
            await db.SaveChangesAsync(ct);

            payroll.Status = "DISTRIBUTED";
            payroll.DistributedBy = auth.Actor!.EmployeeId;
            payroll.DistributedAt = now;
            payroll.UpdatedAt = now;
            AddAudit(db, auth, companyId, "RELEASE", payroll.PayrollId, now, new
            {
                period_start = periodStart,
                employee_count = payroll.TotalEmployees,
                total_net_pay = payroll.TotalNetSalary
            });
            return null;
        }, ct);

    /// <summary>
    /// Why an approved payroll cannot be reopened, or null. Reopening the first cutoff would leave the second one with tax
    /// computed from pay that can still change, whether it is reopened by hand or by an attendance change.
    /// </summary>
    internal static async Task<string?> WhyNotReopenAsync(PayrollDbContext db, PayrollEntity payroll, CancellationToken ct)
    {
        PayrollPeriodEntity period = payroll.PayrollPeriod;
        return period.Cutoff == 1
            && await PayrollConfigurationService.IsTaxOnSecondCutoffAsync(db, payroll.CompanyId, period.StartDate, ct)
            && await db.Payrolls.AnyAsync(p => p.CompanyId == payroll.CompanyId
                && p.PayrollPeriod.PeriodYear == period.PeriodYear
                && p.PayrollPeriod.PeriodMonth == period.PeriodMonth
                && p.PayrollPeriod.Cutoff == 2
                && PayrollPeriodStore.LockedStatuses.Contains(p.Status), ct)
            ? "The second cutoff of this month is already approved, and its tax was computed from this payroll. It cannot be reopened while that one is approved."
            : null;
    }

    /// <summary>
    /// Full reopen cleanup shared by PayrollRunService.ReopenAsync and attendance mutations on APPROVED cutoffs.
    /// Clears approval metadata, deletes payroll_items, and deletes SCHEDULED deduction_schedules inside the caller's Serializable transaction.
    /// </summary>
    internal static async Task ReopenApprovedPayrollInTransactionAsync(
        PayrollDbContext db,
        PayrollEntity payroll,
        long actorId,
        long companyId,
        string auditModule,
        string auditAction,
        object auditNewValues,
        DateTimeOffset now,
        CancellationToken ct)
    {
        List<DeductionScheduleEntity> schedules = await SchedulesOfAsync(db, payroll.PayrollId, ct);
        payroll.Status = "FOR_REVIEW";
        payroll.ApprovedBy = null;
        payroll.ApprovedAt = null;
        payroll.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await DeleteItemsAsync(db, payroll.PayrollId, ct);
        db.DeductionSchedules.RemoveRange(schedules.Where(s => s.Status == "SCHEDULED"));
        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = actorId,
            CompanyId = companyId,
            Module = auditModule,
            Action = auditAction,
            TableName = "payrolls",
            RecordId = payroll.PayrollId,
            NewValues = JsonSerializer.Serialize(auditNewValues),
            CreatedAt = now
        });
    }

    public async Task<ServiceResult<IReadOnlyList<PayrollSheet>>> ListForEmployeeAsync(
        string? sessionToken,
        long companyId,
        long employeeId,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<IReadOnlyList<PayrollSheet>>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        List<PayrollDetailEntity> details = await db.PayrollDetails
            .AsNoTracking()
            .Include(d => d.Payroll).ThenInclude(p => p.PayrollPeriod)
            .Include(d => d.Payroll).ThenInclude(p => p.Company)
            .Include(d => d.Employee).ThenInclude(e => e.Salary)
            .Include(d => d.Items).ThenInclude(i => i.ItemType)
            .Include(d => d.Items).ThenInclude(i => i.Schedule)
            .Where(d => d.EmployeeId == employeeId
                && d.Payroll.CompanyId == companyId
                && PayrollPeriodStore.LockedStatuses.Contains(d.Payroll.Status))
            .OrderByDescending(d => d.Payroll.PayrollPeriod.StartDate)
            .ToListAsync(ct);
        return ServiceResult<IReadOnlyList<PayrollSheet>>.Ok(details.Select(d => ToSheet(d.Payroll, [d])).ToList(), auth);
    }

    public async Task<ServiceResult<ThirteenthMonthReport>> GetThirteenthMonthAsync(
        string? sessionToken,
        long companyId,
        int year,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<ThirteenthMonthReport>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        var rows = await db.PayrollDetails
            .AsNoTracking()
            .Where(d => d.Payroll.CompanyId == companyId
                && d.Payroll.PayrollPeriod.PeriodYear == year
                && PayrollPeriodStore.LockedStatuses.Contains(d.Payroll.Status))
            .Select(d => new { d.PayrollId, d.EmployeeId, d.Employee.EmployeeCode, d.Employee.EmployeeName, d.BasicEarned })
            .ToListAsync(ct);

        return ServiceResult<ThirteenthMonthReport>.Ok(
            new ThirteenthMonthReport(
                year,
                rows.Select(r => r.PayrollId).Distinct().Count(),
                rows.GroupBy(r => (r.EmployeeId, r.EmployeeCode, r.EmployeeName))
                    .Select(g => new ThirteenthMonthRow(
                        g.Key.EmployeeCode,
                        g.Key.EmployeeName,
                        g.Count(),
                        g.Sum(r => r.BasicEarned),
                        Math.Round(g.Sum(r => r.BasicEarned) / 12m, 2, MidpointRounding.AwayFromZero)))
                    .OrderBy(r => r.EmployeeName, StringComparer.OrdinalIgnoreCase)
                    .ToList()),
            auth);
    }

    /// <summary>Why nothing was saved. Plain text means the payroll is no longer in the expected state.</summary>
    private sealed record Refusal(ServiceErrorCode Code, string Message)
    {
        public static implicit operator Refusal(string message) => new(ServiceErrorCode.Conflict, message);
    }

    private sealed record OpenPayroll(PayrollSheet Sheet, PayrollRules Rules, PayrollRun Run);

    /// <summary>Computes an open cutoff from current data plus saved edits. Fails if the payroll is already approved.</summary>
    private async Task<ServiceResult<OpenPayroll>> LoadOpenAsync(
        string? sessionToken,
        long companyId,
        DateOnly periodStart,
        CancellationToken ct)
    {
        var loaded = await computation.LoadRunAsync(sessionToken, companyId, periodStart: periodStart, ct: ct);
        if (!loaded.IsSuccess || loaded.Data is null)
        {
            return ServiceResult<OpenPayroll>.Fail(loaded.ErrorCode, loaded.Message, loaded.Authorization);
        }

        await using var db = _contextFactory();
        return await BuildOpenAsync(db, companyId, loaded.Data, loaded.Authorization, ct);
    }

    private static async Task<ServiceResult<OpenPayroll>> BuildOpenAsync(
        PayrollDbContext db,
        long companyId,
        PayrollRun run,
        AuthorizationResult? auth,
        CancellationToken ct)
    {
        PayrollRules rules = run.Periods[0];
        PayrollEntity? payroll = await db.Payrolls
            .AsNoTracking()
            .Include(p => p.Details)
            .FirstOrDefaultAsync(p => p.CompanyId == companyId
                && p.PayrollPeriod.PeriodYear == rules.Period.Start.Year
                && p.PayrollPeriod.PeriodMonth == rules.Period.Start.Month
                && p.PayrollPeriod.Cutoff == rules.Period.Cutoff, ct);
        if (payroll is not null && PayrollPeriodStore.LockedStatuses.Contains(payroll.Status))
        {
            return ServiceResult<OpenPayroll>.Fail(ServiceErrorCode.Conflict, "This payroll is already approved. Reopen it to make changes.");
        }

        Dictionary<long, PayrollAdjustments> edits = payroll?.Details.ToDictionary(d => d.EmployeeId, EditsOf) ?? [];
        List<PayrollRow> rows = run.Employees.Select(e =>
        {
            PayrollAdjustments edit = edits.GetValueOrDefault(e.DatabaseId ?? 0, PayrollAdjustments.None);
            PayrollResult pay = run.Compute(e, rules, edit);
            List<AttendanceRecord> days = run.Attendance
                .Where(a => a.EmployeeId == e.EmployeeId
                    && DateOnly.FromDateTime(a.Date) >= rules.Period.Start
                    && DateOnly.FromDateTime(a.Date) <= rules.Period.End)
                .ToList();
            List<string> unconfirmed = days.Where(d => d.IsUnconfirmed)
                .OrderBy(d => d.Date)
                .Select(d => d.Date.ToString("MMM d", CultureInfo.InvariantCulture))
                .ToList();
            string? problem = Joined(
                unconfirmed.Count > 0 ? $"missing clock-in or clock-out on {string.Join(", ", unconfirmed)}" : null,
                pay.MissingSettings.Count > 0
                    ? $"no deduction setting saved for {DeductionTypes.Labels(pay.MissingSettings)}. Set it in Payroll & Deductions"
                    : null,
                !pay.IsTaxPending ? null
                    : rules.OtherCutoff!.IsSaved
                        ? "the first cutoff was approved before its taxable pay was kept. Reopen it and approve it again"
                        : "approve the first cutoff first",
                pay.NetPay < 0m ? $"deductions are ₱{-pay.NetPay:N2} more than pay" : null);
            string? note = Joined(
                days.Count == 0 ? "no attendance imported" : null,
                pay.GrossPay <= 0m ? "no pay, so no contributions or tax" : null,
                rules.SharedContributions.TryGetValue(e.DatabaseId ?? 0, out var shared)
                    ? $"{DeductionTypes.Labels(shared)} also deducted by another company"
                    : null);
            return new PayrollRow(e, pay, edit, problem, note) { HasNoAttendance = days.Count == 0 };
        }).ToList();

        return ServiceResult<OpenPayroll>.Ok(
            new OpenPayroll(
                new PayrollSheet(rules.Period, PayrollState.Open, rows)
                {
                    Preview = (row, edit) => run.Compute(row.Employee, rules, edit),
                    Warnings = WarningsFor(rules, rows)
                },
                rules,
                run),
            auth);
    }

    private static string? Joined(params string?[] parts)
    {
        string text = string.Join("; ", parts.Where(p => p is not null));
        return text.Length == 0 ? null : text;
    }

    /// <summary>Tax that will not be collected when the whole month's tax is taken on the second cutoff.</summary>
    private static List<PayrollWarning> WarningsFor(PayrollRules rules, List<PayrollRow> rows)
    {
        if (rules.OtherCutoff is not { } other)
        {
            return [];
        }
        if (rules.Period.Cutoff == 1)
        {
            return other.State == OtherCutoffState.Released
                ? [new("SECOND_CUTOFF_RELEASED", $"The payroll of {other.Period.Label} is already released, so tax on this cutoff will not be collected.")]
                : [];
        }
        if (other.State == OtherCutoffState.NothingRecorded)
        {
            return [new("NO_FIRST_CUTOFF", $"There is no attendance or payroll for {other.Period.Label}. Tax is computed on this cutoff only.")];
        }
        if (!other.IsReady)
        {
            return [];
        }

        HashSet<long> paid = rows.Where(r => r.Pay.GrossPay > 0m).Select(r => r.Employee.DatabaseId ?? 0).ToHashSet();
        return other.Taxable
            .Where(t => t.Taxable > 0m && !paid.Contains(t.EmployeeId))
            .Select(t => (Person: t, Amount: rules.SettingOf(t.EmployeeId, DeductionTypes.Tax) switch
            {
                { IsEnrolled: false } => 0m,
                { CustomAmount: { } custom } => custom,
                _ => PayrollCalculator.ComputeMonthTax(t.Taxable!.Value, 0m, rules.TaxBrackets)
            }))
            .Where(t => t.Amount > 0m)
            .Select(t => new PayrollWarning(
                "UNCOLLECTED_TAX",
                string.Create(CultureInfo.InvariantCulture, $"{t.Person.EmployeeName} ({t.Person.EmployeeCode}): ₱{t.Amount:N2} of tax from the first cutoff will not be collected."),
                t.Person.EmployeeCode,
                t.Amount))
            .ToList();
    }

    /// <summary>Runs a change on an open payroll in one transaction, creating the payroll if needed.</summary>
    private async Task<ServiceResult<bool>> WriteAsync(
        AuthorizationResult auth,
        long companyId,
        PayrollPeriod period,
        Func<PayrollDbContext, PayrollEntity, DateTimeOffset, Task<Refusal?>> change,
        CancellationToken ct) =>
        await InTransactionAsync(auth, async (db, now) =>
        {
            (PayrollEntity? payroll, Refusal? locked) = await OpenRowAsync(db, auth, companyId, period, now, ct);
            return payroll is null ? locked : await change(db, payroll, now);
        }, ct);

    /// <summary>Finds or adds the saved row of an open payroll.</summary>
    private static async Task<(PayrollEntity? Payroll, Refusal? Locked)> OpenRowAsync(
        PayrollDbContext db,
        AuthorizationResult auth,
        long companyId,
        PayrollPeriod period,
        DateTimeOffset now,
        CancellationToken ct)
    {
        PayrollPeriodEntity periodRow = await PayrollPeriodStore.GetOrCreateAsync(db, companyId, period, now, ct);
        PayrollEntity? payroll = await db.Payrolls
            .FirstOrDefaultAsync(p => p.CompanyId == companyId && p.PayrollPeriodId == periodRow.PayrollPeriodId, ct);
        if (payroll is null)
        {
            payroll = new PayrollEntity
            {
                CompanyId = companyId,
                PayrollPeriodId = periodRow.PayrollPeriodId,
                CreatedBy = auth.Actor!.EmployeeId,
                CreatedAt = now
            };
            db.Payrolls.Add(payroll);
        }
        else if (PayrollPeriodStore.LockedStatuses.Contains(payroll.Status))
        {
            return (null, "This payroll was already approved by someone else.");
        }
        payroll.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return (payroll, null);
    }

    private async Task<ServiceResult<bool>> ChangeApprovedAsync(
        string? sessionToken,
        long companyId,
        DateOnly periodStart,
        Func<PayrollDbContext, PayrollEntity, AuthorizationResult, DateTimeOffset, Task<Refusal?>> change,
        CancellationToken ct)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }

        return await InTransactionAsync(auth, async (db, now) =>
        {
            PayrollEntity? payroll = await db.Payrolls
                .Include(p => p.PayrollPeriod)
                .FirstOrDefaultAsync(p => p.CompanyId == companyId && p.PayrollPeriod.StartDate == periodStart, ct);
            if (payroll?.Status != "APPROVED")
            {
                return payroll?.Status == "DISTRIBUTED"
                    ? "This payroll is already released and can no longer change."
                    : "This payroll is not approved yet.";
            }
            return await change(db, payroll, auth, now);
        }, ct);
    }

    /// <summary>Serializable, so two people approving or releasing at once cannot both succeed and pay a loan twice.</summary>
    private async Task<ServiceResult<bool>> InTransactionAsync(
        AuthorizationResult auth,
        Func<PayrollDbContext, DateTimeOffset, Task<Refusal?>> work,
        CancellationToken ct)
    {
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            Refusal? refusal = await work(db, _timeProvider.GetUtcNow());
            if (refusal is not null)
            {
                return ServiceResult<bool>.Fail(refusal.Code, refusal.Message, auth);
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return ServiceResult<bool>.Ok(true, auth);
        }
        catch (Exception ex) when (ConcurrentWrite.IsConflict(ex))
        {
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.Conflict,
                "Someone else changed this payroll at the same time. Nothing was saved. Reload and try again.",
                auth);
        }
    }

    /// <summary>Saves every row with the details its payslip prints, and returns the rows as saved.</summary>
    private static async Task<IReadOnlyList<PayrollRow>> WriteDetailsAsync(
        PayrollDbContext db,
        PayrollEntity payroll,
        PayrollSheet sheet,
        DateTimeOffset now,
        CancellationToken ct)
    {
        Dictionary<string, long> types = await ItemTypesAsync(db, sheet, now, ct);
        List<PayrollDetailEntity> details = await db.PayrollDetails.Where(d => d.PayrollId == payroll.PayrollId).ToListAsync(ct);
        HashSet<long> paid = sheet.Rows.Select(r => r.Employee.DatabaseId!.Value).ToHashSet();
        db.PayrollDetails.RemoveRange(details.Where(d => !paid.Contains(d.EmployeeId)));
        // An employee can belong to several companies; the payslip names the one that pays.
        string companyName = await db.Companies.Where(c => c.CompanyId == payroll.CompanyId).Select(c => c.CompanyName).SingleAsync(ct);
        var written = new List<(PayrollRow Row, PayrollDetailEntity Detail)>();

        foreach (PayrollRow row in sheet.Rows)
        {
            long employeeId = row.Employee.DatabaseId!.Value;
            PayrollDetailEntity? detail = details.FirstOrDefault(d => d.EmployeeId == employeeId);
            if (detail is null)
            {
                detail = new PayrollDetailEntity { PayrollId = payroll.PayrollId, EmployeeId = employeeId, CreatedAt = now };
                db.PayrollDetails.Add(detail);
            }
            Fill(detail, row.Pay, row.Edits, now);
            detail.EmployeeCodeSnapshot = row.Employee.EmployeeId;
            detail.EmployeeNameSnapshot = row.Employee.FullName;
            detail.CompanyNameSnapshot = companyName;
            detail.ShiftSnapshot = row.Employee.Shift;
            written.Add((row, detail));

            foreach (PayLine line in row.Pay.Lines.Where(l => l.Code != PayrollItemCodes.Basic))
            {
                detail.Items.Add(new PayrollItemEntity
                {
                    ItemTypeId = types[line.Code],
                    Amount = line.Amount,
                    Remarks = line.Label.Length <= 250 ? line.Label : line.Label[..250],
                    CreatedAt = now,
                    Schedule = line.DeductionId is not { } deductionId ? null : new DeductionScheduleEntity
                    {
                        DeductionId = deductionId,
                        PayrollPeriodId = payroll.PayrollPeriodId,
                        Amount = line.Amount,
                        Status = "SCHEDULED",
                        CreatedAt = now,
                        UpdatedAt = now
                    }
                });
            }
        }
        await db.SaveChangesAsync(ct);
        return written.Select(w => w.Row with
        {
            DetailId = w.Detail.PayrollDetailId,
            Saved = new PayslipDetails(w.Row.Employee.EmployeeId, w.Row.Employee.FullName, companyName, w.Row.Employee.Shift)
        }).ToList();
    }

    private static async Task<Dictionary<string, long>> ItemTypesAsync(
        PayrollDbContext db,
        PayrollSheet sheet,
        DateTimeOffset now,
        CancellationToken ct)
    {
        List<PayLine> lines = sheet.Rows.SelectMany(r => r.Pay.Lines)
            .Where(l => l.Code != PayrollItemCodes.Basic)
            .DistinctBy(l => l.Code)
            .ToList();
        List<string> codes = lines.Select(l => l.Code).ToList();
        List<PayrollItemTypeEntity> types = await db.PayrollItemTypes.Where(t => codes.Contains(t.ItemCode)).ToListAsync(ct);
        foreach (PayLine line in lines.Where(l => types.All(t => t.ItemCode != l.Code)))
        {
            var type = new PayrollItemTypeEntity
            {
                ItemCode = line.Code,
                ItemName = line.Label,
                Category = line.Kind switch
                {
                    PayLineKind.Earning => "EARNING",
                    PayLineKind.Deduction => "DEDUCTION",
                    _ => "EMPLOYER_CONTRIBUTION"
                },
                CreatedAt = now,
                UpdatedAt = now
            };
            types.Add(type);
            db.PayrollItemTypes.Add(type);
        }
        await db.SaveChangesAsync(ct);
        return types.ToDictionary(t => t.ItemCode, t => t.ItemTypeId);
    }

    private static void Fill(PayrollDetailEntity detail, PayrollResult pay, PayrollAdjustments edits, DateTimeOffset now)
    {
        detail.DailyRate = pay.DailyRate;
        detail.BasicSalary = pay.BasicPay;
        detail.TotalAllowances = pay.Allowances;
        detail.TotalOvertime = pay.OvertimePay;
        detail.TotalOtherEarnings = pay.GrossPay - pay.BasicPay - pay.Allowances - pay.OvertimePay;
        detail.GrossSalary = pay.GrossPay;
        detail.TotalDeductions = pay.TotalDeductions;
        detail.NetSalary = pay.NetPay;
        detail.BasicEarned = pay.BasicEarned;
        detail.TaxableIncome = pay.TaxableIncome;
        detail.ManualEdits = edits == PayrollAdjustments.None ? null : JsonSerializer.Serialize(edits);
        detail.UpdatedAt = now;
    }

    private static PayrollAdjustments EditsOf(PayrollDetailEntity detail) =>
        detail.ManualEdits is null
            ? PayrollAdjustments.None
            : JsonSerializer.Deserialize<PayrollAdjustments>(detail.ManualEdits) ?? PayrollAdjustments.None;

    private static async Task<List<DeductionScheduleEntity>> SchedulesOfAsync(PayrollDbContext db, long payrollId, CancellationToken ct)
    {
        List<long> ids = await db.PayrollItems
            .Where(i => i.PayrollDetail.PayrollId == payrollId && i.ScheduleId != null)
            .Select(i => i.ScheduleId!.Value)
            .ToListAsync(ct);
        return await db.DeductionSchedules.Include(s => s.Deduction).Where(s => ids.Contains(s.ScheduleId)).ToListAsync(ct);
    }

    private static Task<int> DeleteItemsAsync(PayrollDbContext db, long payrollId, CancellationToken ct) =>
        db.PayrollItems.Where(i => i.PayrollDetail.PayrollId == payrollId).ExecuteDeleteAsync(ct);

    private static IQueryable<PayrollEntity> SavedPayrolls(PayrollDbContext db, long companyId) =>
        db.Payrolls
            .AsNoTracking()
            .AsSplitQuery()
            .Include(p => p.PayrollPeriod)
            .Include(p => p.Company)
            .Include(p => p.Details).ThenInclude(d => d.Employee).ThenInclude(e => e.Salary)
            .Include(p => p.Details).ThenInclude(d => d.Items).ThenInclude(i => i.ItemType)
            .Include(p => p.Details).ThenInclude(d => d.Items).ThenInclude(i => i.Schedule)
            .Where(p => p.CompanyId == companyId);

    internal static PayrollSheet ToSheet(PayrollEntity payroll, IEnumerable<PayrollDetailEntity> details)
    {
        PayrollPeriodEntity p = payroll.PayrollPeriod;
        var period = new PayrollPeriod(p.StartDate, p.EndDate, p.PayDate, p.Cutoff);
        return new PayrollSheet(
            period,
            payroll.Status == "DISTRIBUTED" ? PayrollState.Released : PayrollState.Approved,
            details.OrderBy(d => d.Employee.EmployeeName, StringComparer.OrdinalIgnoreCase)
                .Select(d =>
                {
                    EmployeeRecord employee = ToEmployee(d.Employee, payroll.Company);
                    return new PayrollRow(employee, ToResult(d, period), EditsOf(d))
                    {
                        DetailId = d.PayrollDetailId,
                        Saved = new PayslipDetails(
                            d.EmployeeCodeSnapshot ?? employee.EmployeeId,
                            d.EmployeeNameSnapshot ?? employee.FullName,
                            d.CompanyNameSnapshot ?? payroll.Company.CompanyName,
                            d.ShiftSnapshot ?? employee.Shift)
                    };
                })
                .ToList())
        {
            ApprovedAt = payroll.ApprovedAt
        };
    }

    private static PayrollResult ToResult(PayrollDetailEntity d, PayrollPeriod period)
    {
        // The daily rate is not stored; a saved payroll shows amounts only.
        var lines = new List<PayLine> { new(PayrollItemCodes.Basic, "Basic Pay", d.BasicSalary, PayLineKind.Earning) };
        lines.AddRange(d.Items.OrderBy(i => i.PayrollItemId).Select(i => new PayLine(
            i.ItemType.ItemCode,
            i.Remarks ?? i.ItemType.ItemName,
            i.Amount,
            i.ItemType.Category switch
            {
                "EARNING" => PayLineKind.Earning,
                "DEDUCTION" => PayLineKind.Deduction,
                _ => PayLineKind.Employer
            },
            i.Schedule?.DeductionId)));
        return new PayrollResult(period, 0m, d.BasicEarned, lines) { TaxableIncome = d.TaxableIncome };
    }

    private static EmployeeRecord ToEmployee(EmployeeEntity e, CompanyEntity company) =>
        CompanyScopeLoader.ToEmployeeRecord(new EmployeeDto(
            e.EmployeeId,
            [new AssignedCompanyInfo(company.CompanyId, company.CompanyName)],
            company.CompanyName,
            e.EmployeeCode,
            e.EmployeeName,
            e.EmployeeEmail,
            e.Status,
            e.Salary?.SalaryType ?? "DAILY",
            e.Salary?.BasicSalary ?? 0m,
            e.CreatedAt,
            e.UpdatedAt,
            DateHired: e.DateHired,
            Shift: e.Shift,
            WorkingDays: e.WorkingDays,
            RestDays: e.RestDays,
            ShiftId: e.ShiftId));

    private Task<AuthorizationResult> AuthorizeAsync(string? sessionToken, long companyId, CancellationToken ct) =>
        authorization.AuthorizeAsync(sessionToken, Permission.ManagePayroll, targetCompanyId: companyId, ct: ct);

    private static void AddAudit(
        PayrollDbContext db,
        AuthorizationResult auth,
        long companyId,
        string action,
        long payrollId,
        DateTimeOffset now,
        object newValues,
        object? oldValues = null) =>
        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor!.EmployeeId,
            CompanyId = companyId,
            Module = AuditModulePayroll,
            Action = action,
            TableName = "payrolls",
            RecordId = payrollId,
            OldValues = oldValues is null ? null : JsonSerializer.Serialize(oldValues),
            NewValues = JsonSerializer.Serialize(newValues),
            CreatedAt = now
        });
}
