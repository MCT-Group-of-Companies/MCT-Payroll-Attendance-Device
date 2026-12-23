using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;

namespace MCT.PayrollAttendance.Services.Payroll;

public enum SettingSection
{
    Salary,
    Schedule,
    Attendance,
    Premium
}

public enum SettingKind
{
    Number,
    YesNo,

    /// <summary>Stored as minutes since midnight.</summary>
    TimeOfDay
}

public sealed record SettingDefinition(
    string Key,
    SettingSection Section,
    string Label,
    string Help,
    decimal Default,
    decimal Min,
    decimal Max,
    bool WholeNumber = false,
    SettingKind Kind = SettingKind.Number);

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
    public const string ShiftStart = "shift_start";
    public const string ShiftEnd = "shift_end";
    public const string BreakStart = "break_start";
    public const string BreakMinutes = "break_minutes";
    public const string RegularHolidayMultiplier = "regular_holiday_multiplier";
    public const string SpecialHolidayMultiplier = "special_holiday_multiplier";
    public const string RestDayMultiplier = "rest_day_multiplier";
    public const string RegularHolidayRestDayMultiplier = "regular_holiday_rest_day_multiplier";
    public const string SpecialHolidayRestDayMultiplier = "special_holiday_rest_day_multiplier";
    public const string PremiumOvertimeMultiplier = "premium_overtime_multiplier";
    public const string PayUnworkedRegularHoliday = "pay_unworked_regular_holiday";
    public const string PayUnworkedSpecialHoliday = "pay_unworked_special_holiday";
    public const string NightDifferentialRate = "night_differential_rate";
    public const string NightStart = "night_start";
    public const string NightEnd = "night_end";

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
            "Release salary on the Friday before when payday is a Saturday or Sunday.", 0m, 0m, 1m, true, SettingKind.YesNo),

        new(OvertimeMultiplier, SettingSection.Attendance, "Overtime rate multiplier",
            "1.25 pays 125% of the hourly rate.", 1.25m, 1m, 5m),
        new(OvertimeMinimumMinutes, SettingSection.Attendance, "Minimum overtime (minutes per day)",
            "Overtime shorter than this is not paid.", 0m, 0m, 240m, true),
        new(GracePeriodMinutes, SettingSection.Attendance, "Late grace period (minutes per day)",
            "Lateness up to this many minutes is not deducted.", 0m, 0m, 120m, true),
        new(LateMultiplier, SettingSection.Attendance, "Late deduction multiplier",
            "1 deducts the exact time lost. 0 turns the deduction off.", 1m, 0m, 5m),
        new(UndertimeMultiplier, SettingSection.Attendance, "Undertime deduction multiplier",
            "1 deducts the exact time lost. 0 turns the deduction off.", 1m, 0m, 5m),
        Time(ShiftStart, SettingSection.Attendance, "Shift starts", "Clocking in after this is late.", 8 * 60),
        Time(ShiftEnd, SettingSection.Attendance, "Shift ends", "Time after this is overtime. For a night shift, enter the time the next morning.", 17 * 60),
        Time(BreakStart, SettingSection.Attendance, "Break starts", "Start of the unpaid meal break.", 12 * 60),
        new(BreakMinutes, SettingSection.Attendance, "Break length (minutes)", "0 = no unpaid break.", 60m, 0m, 180m, true),

        new(RegularHolidayMultiplier, SettingSection.Premium, "Regular holiday worked",
            "1 = normal pay. 2 = double pay.", 1m, 1m, 5m),
        new(SpecialHolidayMultiplier, SettingSection.Premium, "Special holiday worked",
            "1 = normal pay. 1.3 = 30% more.", 1m, 1m, 5m),
        new(RestDayMultiplier, SettingSection.Premium, "Rest day worked",
            "1.3 pays 130% of the daily rate for working on a rest day.", 1.30m, 1m, 5m),
        new(RegularHolidayRestDayMultiplier, SettingSection.Premium, "Regular holiday on a rest day",
            "Used when the holiday falls on the employee's rest day.", 1.30m, 1m, 5m),
        new(SpecialHolidayRestDayMultiplier, SettingSection.Premium, "Special holiday on a rest day",
            "Used when the holiday falls on the employee's rest day.", 1.30m, 1m, 5m),
        new(PremiumOvertimeMultiplier, SettingSection.Premium, "Overtime on a premium day",
            "Multiplies the premium day's hourly rate. Only used on days that pay more than normal.", 1.30m, 1m, 5m),
        new(PayUnworkedRegularHoliday, SettingSection.Premium, "Pay daily staff for unworked regular holidays",
            "One day's pay if they worked at least one day in the cutoff.", 1m, 0m, 1m, true, SettingKind.YesNo),
        new(PayUnworkedSpecialHoliday, SettingSection.Premium, "Pay daily staff for unworked special holidays",
            "One day's pay if they worked at least one day in the cutoff.", 0m, 0m, 1m, true, SettingKind.YesNo),
        new(NightDifferentialRate, SettingSection.Premium, "Night differential",
            "0.10 adds 10% of the hourly rate for each night hour. 0 = none.", 0.10m, 0m, 1m),
        Time(NightStart, SettingSection.Premium, "Night hours start", "Start of the hours that earn night differential.", 22 * 60),
        Time(NightEnd, SettingSection.Premium, "Night hours end", "End of the hours that earn night differential.", 6 * 60)
    ];

    private static SettingDefinition Time(string key, SettingSection section, string label, string help, int minutes) =>
        new(key, section, label, help, minutes, 0m, 1439m, true, SettingKind.TimeOfDay);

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
    public const string SssEmployer = "SSS_ER";
    public const string PhilHealthEmployer = "PHILHEALTH_ER";
    public const string PagIbigEmployer = "PAGIBIG_ER";
    public const string Tax = "WITHHOLDING_TAX";
    public const string Overtime = "OVERTIME_PAY";
    public const string Allowance = "ALLOWANCE";
    public const string HolidayPay = "HOLIDAY_PAY";
    public const string RestDayPay = "REST_DAY_PAY";
    public const string NightDifferential = "NIGHT_DIFF";
    public const string Bonus = "BONUS";
    public const string AdvancePay = "ADVANCE_PAY";
    public const string AttendanceDeduction = "ATTENDANCE_DED";
    public const string Loan = "LOAN";
    public const string CashAdvance = "CASH_ADVANCE";
    public const string OtherDeduction = "OTHER_DEDUCTION";

    /// <summary>Basic pay is a column of payroll_details, not a stored item type.</summary>
    public const string Basic = "BASIC";

    public static readonly string[] Contributions = [SssEmployee, PhilHealthEmployee, PagIbigEmployee];

    public static readonly string[] Loans = [Loan, CashAdvance, OtherDeduction];

    private static readonly HashSet<string> BuiltIn =
    [
        Basic, .. Contributions, SssEmployer, PhilHealthEmployer, PagIbigEmployer, Tax, Overtime, Allowance, HolidayPay,
        RestDayPay, NightDifferential, Bonus, AdvancePay, AttendanceDeduction, .. Loans
    ];

    /// <summary>True for an allowance or deduction category the company created itself.</summary>
    public static bool IsCompanyItem(string code) => !BuiltIn.Contains(code);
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

/// <summary>The part of a loan or cash advance due in one cutoff.</summary>
public sealed record LoanInstallment(long DeductionId, long EmployeeId, string Code, string Label, decimal Amount);

public enum HolidayType
{
    Regular,
    Special
}

/// <summary>Everything needed to compute one cutoff for one company.</summary>
public sealed record PayrollRules(
    PayrollPeriod Period,
    SettingsSnapshot Settings,
    IReadOnlyList<ContributionRateEntity> ContributionRates,
    IReadOnlyList<TaxBracketEntity> TaxBrackets,
    IReadOnlyDictionary<string, string> ContributionFrequencies,
    IReadOnlyList<CompanyItemRule> Items)
{
    public IReadOnlyDictionary<DateOnly, HolidayType> Holidays { get; init; } = new Dictionary<DateOnly, HolidayType>();

    public IReadOnlyList<LoanInstallment> Loans { get; init; } = [];
}
