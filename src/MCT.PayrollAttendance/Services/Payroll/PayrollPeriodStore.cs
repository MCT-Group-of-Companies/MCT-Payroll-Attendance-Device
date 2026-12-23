using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;

namespace MCT.PayrollAttendance.Services.Payroll;

/// <summary>Finds or creates the payroll_periods row for a computed cutoff.</summary>
public static class PayrollPeriodStore
{
    /// <summary>Statuses whose numbers are final until the payroll is reopened.</summary>
    public static readonly string[] LockedStatuses = ["APPROVED", "DISTRIBUTED"];

    public static async Task<PayrollPeriodEntity> GetOrCreateAsync(
        PayrollDbContext db,
        long companyId,
        PayrollPeriod period,
        DateTimeOffset now,
        CancellationToken ct)
    {
        short year = (short)period.Start.Year;
        short month = (short)period.Start.Month;
        short cutoff = (short)period.Cutoff;

        // Prefer the company's own period; reuse an older shared one only when its dates still match.
        List<PayrollPeriodEntity> candidates = await db.PayrollPeriods
            .Where(p => p.PeriodYear == year && p.PeriodMonth == month && p.Cutoff == cutoff
                && (p.CompanyId == companyId || p.CompanyId == null))
            .ToListAsync(ct);
        PayrollPeriodEntity? own = candidates.FirstOrDefault(p => p.CompanyId == companyId);
        if (own is not null)
        {
            // The schedule changed after this row was created. Schedule changes are refused once a payroll is approved.
            own.StartDate = period.Start;
            own.EndDate = period.End;
            own.PayDate = period.PayDate;
            await db.SaveChangesAsync(ct);
            return own;
        }

        PayrollPeriodEntity? shared = candidates.FirstOrDefault(p => p.StartDate == period.Start && p.EndDate == period.End);
        if (shared is not null)
        {
            return shared;
        }

        var created = new PayrollPeriodEntity
        {
            CompanyId = companyId,
            PeriodName = $"{period.Start.ToString("MMM yyyy", CultureInfo.InvariantCulture)} - {(cutoff == 1 ? "1st Half" : "2nd Half")}",
            PeriodYear = year,
            PeriodMonth = month,
            Cutoff = cutoff,
            StartDate = period.Start,
            EndDate = period.End,
            PayDate = period.PayDate,
            CreatedAt = now
        };
        db.PayrollPeriods.Add(created);
        await db.SaveChangesAsync(ct);
        return created;
    }

    /// <summary>Date ranges of this company's approved or released payrolls. Nothing they were computed from may change.</summary>
    public static async Task<List<(DateOnly Start, DateOnly End)>> LockedRangesAsync(
        PayrollDbContext db,
        long companyId,
        CancellationToken ct) =>
        (await db.Payrolls
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId && LockedStatuses.Contains(p.Status))
            .Select(p => new { p.PayrollPeriod.StartDate, p.PayrollPeriod.EndDate })
            .ToListAsync(ct))
        .Select(p => (p.StartDate, p.EndDate))
        .ToList();
}
