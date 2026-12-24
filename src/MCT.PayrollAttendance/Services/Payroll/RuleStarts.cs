using MCT.PayrollAttendance.Data;

namespace MCT.PayrollAttendance.Services.Payroll;

/// <summary>
/// The dates a rule saved now would start on. Nobody types a start date: a change begins with the current cutoff,
/// or with the next one whose payroll is not approved, so approved pay never changes.
/// </summary>
/// <param name="Today">The day these were worked out.</param>
/// <param name="Cutoff">For most rules: the first day of a cutoff.</param>
/// <param name="Month">For rules that decide how a month is split: the 1st, so no month is ever split in two ways.</param>
public sealed record RuleStarts(DateOnly Today, DateOnly Cutoff, DateOnly Month)
{
    public static async Task<RuleStarts> LoadAsync(
        PayrollDbContext db,
        long companyId,
        SettingHistory history,
        DateOnly today,
        CancellationToken ct) =>
        Compute(today, history, await PayrollPeriodStore.LockedRangesAsync(db, companyId, ct));

    public static RuleStarts Compute(DateOnly today, SettingHistory history, IReadOnlyCollection<(DateOnly Start, DateOnly End)> locked)
    {
        PayrollPeriod cutoff = PaySchedule.ForDate(today, history);
        var month = new DateOnly(today.Year, today.Month, 1);
        if (cutoff.Cutoff != 1)
        {
            month = month.AddMonths(1);
        }

        while (locked.Any(l => l.Start <= cutoff.End && l.End >= cutoff.Start))
        {
            cutoff = PaySchedule.ForDate(cutoff.End.AddDays(1), history);
        }
        while (locked.Any(l => l.End >= month))
        {
            month = month.AddMonths(1);
        }
        return new RuleStarts(today, cutoff.Start, month);
    }

    public DateOnly For(string settingKey) => settingKey == PayrollSettingCatalog.FirstCutoffEndDay ? Month : Cutoff;
}
