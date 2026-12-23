using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;

namespace MCT.PayrollAttendance.Services.Payroll;

public enum SettingSection
{
    Salary,
    Schedule,
    Attendance
}

public sealed record SettingDefinition(
    string Key,
    SettingSection Section,
    string Label,
    string Help,
    decimal Default,
    decimal Min,
    decimal Max,
    bool WholeNumber = false);

/// <summary>Every per-company payroll setting, with its default and allowed range.</summary>
public static class PayrollSettingCatalog
{
    public const string WorkingDaysPerMonth = "working_days_per_month";
    public const string HoursPerDay = "hours_per_day";
    public const string FirstCutoffEndDay = "first_cutoff_end_day";
    public const string FirstPayDelayDays = "first_pay_delay_days";
    public const string SecondPayDelayDays = "second_pay_delay_days";
    public const string MoveWeekendPayToFriday = "move_weekend_pay_to_friday";
    public const string OvertimeMultiplier = "overtime_multiplier";
    public const string OvertimeMinimumMinutes = "overtime_minimum_minutes";
    public const string GracePeriodMinutes = "grace_period_minutes";
    public const string LateMultiplier = "late_multiplier";
    public const string UndertimeMultiplier = "undertime_multiplier";

    public static IReadOnlyList<SettingDefinition> All { get; } =
    [
        new(WorkingDaysPerMonth, SettingSection.Salary, "Working days per month",
            "Daily rate = monthly salary ÷ this number. Common values: 22, 26, or 26.0833 (313 ÷ 12).", 22m, 1m, 31m),
        new(HoursPerDay, SettingSection.Salary, "Working hours per day",
            "Hourly rate = daily rate ÷ this number.", 8m, 1m, 24m),

        new(FirstCutoffEndDay, SettingSection.Schedule, "First cutoff ends on day",
            "First cutoff runs from the 1st to this day. The second runs from the next day to month end.", 15m, 5m, 25m, true),
        new(FirstPayDelayDays, SettingSection.Schedule, "First cutoff: days until payday",
            "Days after the cutoff ends when salary is released. 0 = same day.", 0m, 0m, 15m, true),
        new(SecondPayDelayDays, SettingSection.Schedule, "Second cutoff: days until payday",
            "Days after month end when salary is released. 0 = last day of the month.", 0m, 0m, 15m, true),
        new(MoveWeekendPayToFriday, SettingSection.Schedule, "Move weekend paydays to Friday",
            "1 = yes, 0 = no.", 0m, 0m, 1m, true),

        new(OvertimeMultiplier, SettingSection.Attendance, "Overtime rate multiplier",
            "1.25 pays 125% of the hourly rate.", 1.25m, 1m, 5m),
        new(OvertimeMinimumMinutes, SettingSection.Attendance, "Minimum overtime (minutes per day)",
            "Overtime shorter than this is not paid.", 0m, 0m, 240m, true),
        new(GracePeriodMinutes, SettingSection.Attendance, "Late grace period (minutes per day)",
            "Lateness up to this many minutes is not deducted.", 0m, 0m, 120m, true),
        new(LateMultiplier, SettingSection.Attendance, "Late deduction multiplier",
            "1 deducts the exact time lost. 0 turns the deduction off.", 1m, 0m, 5m),
        new(UndertimeMultiplier, SettingSection.Attendance, "Undertime deduction multiplier",
            "1 deducts the exact time lost. 0 turns the deduction off.", 1m, 0m, 5m)
    ];

    public static SettingDefinition Get(string key) => All.First(d => d.Key == key);
}

public sealed class SettingsSnapshot(IReadOnlyDictionary<string, decimal> values)
{
    public static SettingsSnapshot Defaults { get; } = new(new Dictionary<string, decimal>());

    public decimal this[string key] =>
        values.TryGetValue(key, out decimal value) ? value : PayrollSettingCatalog.Get(key).Default;
}

/// <summary>Dated setting values for one company; falls back to shared rows, then catalog defaults.</summary>
public sealed class SettingHistory(IEnumerable<PayrollSettingEntity> rows)
{
    private readonly List<PayrollSettingEntity> _rows = rows.ToList();

    public static async Task<SettingHistory> LoadAsync(PayrollDbContext db, long companyId, CancellationToken ct) =>
        new(await db.PayrollSettings
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId || s.CompanyId == null)
            .ToListAsync(ct));

    public SettingsSnapshot At(DateOnly date)
    {
        var values = new Dictionary<string, decimal>();
        foreach (SettingDefinition def in PayrollSettingCatalog.All)
        {
            PayrollSettingEntity? row = _rows
                .Where(r => r.SettingKey == def.Key
                    && r.EffectiveFrom <= date
                    && (r.EffectiveTo is null || r.EffectiveTo >= date))
                .OrderByDescending(r => r.CompanyId.HasValue)
                .ThenByDescending(r => r.EffectiveFrom)
                .FirstOrDefault();

            if (row is not null
                && decimal.TryParse(row.SettingValue, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsed))
            {
                values[def.Key] = parsed;
            }
        }
        return new SettingsSnapshot(values);
    }
}

public sealed record PayrollPeriod(DateOnly Start, DateOnly End, DateOnly PayDate, int Cutoff)
{
    public string Label => string.Create(CultureInfo.InvariantCulture, $"{Start:MMM d} – {End:MMM d, yyyy}");

    public string Code => string.Create(CultureInfo.InvariantCulture, $"{Start:yyyy-MM}{(Cutoff == 1 ? "A" : "B")}");

    public string PayDateLabel => PayDate.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
}

public static class PaySchedule
{
    /// <summary>Finds the cutoff containing a date, using the schedule in effect on the 1st of that month.</summary>
    public static PayrollPeriod ForDate(DateOnly date, SettingHistory history)
    {
        var monthStart = new DateOnly(date.Year, date.Month, 1);
        SettingsSnapshot s = history.At(monthStart);
        var firstEnd = monthStart.AddDays((int)s[PayrollSettingCatalog.FirstCutoffEndDay] - 1);
        bool isFirst = date <= firstEnd;

        DateOnly start = isFirst ? monthStart : firstEnd.AddDays(1);
        DateOnly end = isFirst ? firstEnd : monthStart.AddMonths(1).AddDays(-1);
        DateOnly payDate = end.AddDays((int)s[isFirst
            ? PayrollSettingCatalog.FirstPayDelayDays
            : PayrollSettingCatalog.SecondPayDelayDays]);

        if (s[PayrollSettingCatalog.MoveWeekendPayToFriday] == 1m)
        {
            payDate = payDate.DayOfWeek switch
            {
                DayOfWeek.Saturday => payDate.AddDays(-1),
                DayOfWeek.Sunday => payDate.AddDays(-2),
                _ => payDate
            };
        }

        return new PayrollPeriod(start, end, payDate, isFirst ? 1 : 2);
    }
}

public static class PayrollItemCodes
{
    public const string SssEmployee = "SSS_EE";
    public const string PhilHealthEmployee = "PHILHEALTH_EE";
    public const string PagIbigEmployee = "PAGIBIG_EE";

    public static readonly string[] Contributions = [SssEmployee, PhilHealthEmployee, PagIbigEmployee];
}

/// <summary>A company allowance or deduction as it applies to one cutoff.</summary>
public sealed record CompanyItemRule(
    string Code,
    string Name,
    bool IsEarning,
    string Frequency,
    string CalcMethod,
    decimal Amount,
    string Eligibility,
    bool IsTaxable,
    IReadOnlySet<long> EmployeeIds);

/// <summary>Everything needed to compute one cutoff for one company.</summary>
public sealed record PayrollRules(
    PayrollPeriod Period,
    SettingsSnapshot Settings,
    IReadOnlyList<ContributionRateEntity> ContributionRates,
    IReadOnlyList<TaxBracketEntity> TaxBrackets,
    IReadOnlyDictionary<string, string> ContributionFrequencies,
    IReadOnlyList<CompanyItemRule> Items);
