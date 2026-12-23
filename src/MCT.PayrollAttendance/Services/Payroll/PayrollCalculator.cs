using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Models;

namespace MCT.PayrollAttendance.Services.Payroll;

/// <summary>Manual edits made on the payroll screen. Null means "use the computed value".</summary>
public sealed record PayrollAdjustments(
    decimal? OvertimePay = null,
    decimal? AttendanceDeduction = null,
    decimal Bonus = 0m,
    int AdvanceDays = 0,
    string Remarks = "")
{
    public static PayrollAdjustments None { get; } = new();
}

public enum PayLineKind
{
    Earning,
    Deduction,

    /// <summary>Employer's share. Shown to payroll only; it does not change the employee's pay.</summary>
    Employer
}

public sealed record PayLine(string Code, string Label, decimal Amount, PayLineKind Kind, long? DeductionId = null);

/// <summary>One employee's pay for one cutoff. Every total comes from the lines, whether just computed or loaded from a saved payroll.</summary>
public sealed record PayrollResult(PayrollPeriod Period, decimal DailyRate, decimal BasicEarned, IReadOnlyList<PayLine> Lines)
{
    public decimal BasicPay => Sum(PayrollItemCodes.Basic);
    public decimal Allowances => Sum(PayrollItemCodes.Allowance) + CompanyItems(PayLineKind.Earning);
    public decimal OvertimePay => Sum(PayrollItemCodes.Overtime);
    public decimal HolidayPay => Sum(PayrollItemCodes.HolidayPay);
    public decimal RestDayPay => Sum(PayrollItemCodes.RestDayPay);
    public decimal NightDifferential => Sum(PayrollItemCodes.NightDifferential);
    public decimal AdvancePay => Sum(PayrollItemCodes.AdvancePay);
    public decimal Bonus => Sum(PayrollItemCodes.Bonus);
    public decimal AttendanceDeduction => Sum(PayrollItemCodes.AttendanceDeduction);
    public decimal Sss => Sum(PayrollItemCodes.SssEmployee);
    public decimal PhilHealth => Sum(PayrollItemCodes.PhilHealthEmployee);
    public decimal PagIbig => Sum(PayrollItemCodes.PagIbigEmployee);
    public decimal Tax => Sum(PayrollItemCodes.Tax);
    public decimal Loans => Sum(PayrollItemCodes.Loan);
    public decimal CashAdvances => Sum(PayrollItemCodes.CashAdvance);
    public decimal OtherLoans => Sum(PayrollItemCodes.OtherDeduction);
    public decimal CompanyDeductions => CompanyItems(PayLineKind.Deduction);
    public decimal Statutory => Sss + PhilHealth + PagIbig;

    public decimal GrossPay => Total(PayLineKind.Earning);
    public decimal TotalDeductions => Total(PayLineKind.Deduction);
    public decimal EmployerContributions => Total(PayLineKind.Employer);

    /// <summary>Can be negative when deductions are larger than pay; such a payroll cannot be approved.</summary>
    public decimal NetPay => GrossPay - TotalDeductions;

    private decimal Sum(string code) => Lines.Where(l => l.Code == code).Sum(l => l.Amount);
    private decimal Total(PayLineKind kind) => Lines.Where(l => l.Kind == kind).Sum(l => l.Amount);
    private decimal CompanyItems(PayLineKind kind) =>
        Lines.Where(l => l.Kind == kind && PayrollItemCodes.IsCompanyItem(l.Code)).Sum(l => l.Amount);
}

/// <summary>
/// The only place pay is computed. Payroll, payslips, deductions, and employee profiles all use this for one cutoff.
/// </summary>
public static class PayrollCalculator
{
    private sealed record WorkDay(AttendanceRecord Record, decimal Worked, bool IsRestDay, HolidayType? Holiday, decimal Multiplier);

    public static PayrollResult Compute(
        EmployeeRecord employee,
        IEnumerable<AttendanceRecord> attendance,
        PayrollRules rules,
        PayrollAdjustments? adjustments = null)
    {
        adjustments ??= PayrollAdjustments.None;
        SettingsSnapshot s = rules.Settings;
        PayrollPeriod period = rules.Period;
        bool isDaily = employee.SalaryType.Equals("DAILY", StringComparison.OrdinalIgnoreCase);

        decimal workingDays = s[PayrollSettingCatalog.WorkingDaysPerMonth];
        decimal dailyRate = isDaily ? employee.BasicSalary : employee.BasicSalary / workingDays;
        decimal hourlyRate = dailyRate / s[PayrollSettingCatalog.HoursPerDay];
        decimal monthlySalary = isDaily ? employee.BasicSalary * workingDays : employee.BasicSalary;

        List<WorkDay> days = attendance
            .Where(a => a.EmployeeId.Equals(employee.EmployeeId, StringComparison.OrdinalIgnoreCase))
            .Where(a => DateOnly.FromDateTime(a.Date) >= period.Start && DateOnly.FromDateTime(a.Date) <= period.End)
            .Select(a =>
            {
                DateOnly date = DateOnly.FromDateTime(a.Date);
                bool rest = IsRestDay(employee, date);
                HolidayType? holiday = rules.Holidays.TryGetValue(date, out HolidayType type) ? type : null;
                return new WorkDay(a, DaysWorked(a), rest, holiday, DayMultiplier(rest, holiday, s));
            })
            .ToList();

        // Rest-day work is outside the salary and outside a daily worker's normal days, so it is paid on its own line.
        decimal basicPay = isDaily
            ? Money(dailyRate * days.Where(d => !d.IsRestDay).Sum(d => d.Worked))
            : HalfOf(employee.BasicSalary, period.Cutoff);
        decimal restDayPay = Money(dailyRate * days.Where(d => d.IsRestDay).Sum(d => d.Worked * d.Multiplier));
        decimal holidayPay = Money(dailyRate * (
            days.Where(d => !d.IsRestDay && d.Holiday is not null).Sum(d => d.Worked * (d.Multiplier - 1m))
            + (isDaily ? UnworkedHolidayDays(employee, days, rules) : 0m)));

        decimal overtimeMinimum = s[PayrollSettingCatalog.OvertimeMinimumMinutes];
        decimal overtimePay = Math.Max(0m, Money(adjustments.OvertimePay ?? days
            .Where(d => d.Record.OvertimeMinutes >= overtimeMinimum)
            .Sum(d => d.Record.OvertimeMinutes / 60m * hourlyRate * (d.Multiplier > 1m
                ? d.Multiplier * s[PayrollSettingCatalog.PremiumOvertimeMultiplier]
                : s[PayrollSettingCatalog.OvertimeMultiplier]))));
        decimal nightDifferential = Money(days.Sum(d =>
            d.Record.NightMinutes / 60m * hourlyRate * d.Multiplier * s[PayrollSettingCatalog.NightDifferentialRate]));

        decimal attendanceDeduction = Math.Max(0m, Money(adjustments.AttendanceDeduction
            ?? AttendanceLoss(days, isDaily, dailyRate, hourlyRate, s, d => d.Multiplier)));

        // A monthly salary already covers every working day, so only daily staff can be advanced days not yet recorded.
        decimal advancePay = isDaily
            ? Money(dailyRate * Math.Min(Math.Max(0, adjustments.AdvanceDays), UnrecordedWorkingDays(employee, days, period)))
            : 0m;

        decimal basicLoss = adjustments.AttendanceDeduction is null
            ? Money(AttendanceLoss(days.Where(d => !d.IsRestDay).ToList(), isDaily, dailyRate, hourlyRate, s, _ => 1m))
            : attendanceDeduction;
        decimal basicEarned = Math.Max(0m, basicPay + advancePay - basicLoss);

        var lines = new List<PayLine>
        {
            new(PayrollItemCodes.Basic, isDaily ? "Basic Pay (days worked)" : "Basic Pay (semi-monthly)", basicPay, PayLineKind.Earning)
        };
        void Add(string code, string label, decimal amount, PayLineKind kind = PayLineKind.Earning, long? deductionId = null)
        {
            if (amount != 0m)
            {
                lines.Add(new PayLine(code, label, amount, kind, deductionId));
            }
        }

        Add(PayrollItemCodes.Allowance, "Allowances", HalfOf(employee.Allowances, period.Cutoff));

        decimal nonTaxable = 0m;
        List<CompanyItemRule> items = rules.Items
            .Where(i => AppliesOn(i.Frequency, period.Cutoff) && IsEligible(i, employee, isDaily))
            .ToList();
        decimal ItemAmount(CompanyItemRule item) =>
            Money(item.CalcMethod == "PERCENT_BASIC" ? basicPay * item.Amount : item.Amount);
        foreach (CompanyItemRule item in items.Where(i => i.IsEarning))
        {
            nonTaxable += item.IsTaxable ? 0m : ItemAmount(item);
            Add(item.Code, item.Name, ItemAmount(item));
        }

        Add(PayrollItemCodes.Overtime, "Overtime Pay", overtimePay);
        Add(PayrollItemCodes.HolidayPay, "Holiday Pay", holidayPay);
        Add(PayrollItemCodes.RestDayPay, "Rest Day Pay", restDayPay);
        Add(PayrollItemCodes.NightDifferential, "Night Differential", nightDifferential);
        Add(PayrollItemCodes.AdvancePay, "Advance Pay", advancePay);
        Add(PayrollItemCodes.Bonus, "Bonus / Adjustment", Math.Max(0m, Money(adjustments.Bonus)));

        var (sss, sssEmployer) = Contribution(
            rules, "SSS", PayrollItemCodes.SssEmployee, monthlySalary, employee.HasSss, employee.SssAmount);
        var (philHealth, philHealthEmployer) = Contribution(
            rules, "PHILHEALTH", PayrollItemCodes.PhilHealthEmployee, monthlySalary, employee.HasPhilHealth, employee.PhilHealthAmount);
        var (pagIbig, pagIbigEmployer) = Contribution(
            rules, "PAGIBIG", PayrollItemCodes.PagIbigEmployee, monthlySalary, employee.HasPagIbig, employee.PagIbigAmount);

        decimal gross = lines.Sum(l => l.Amount);
        decimal taxable = Math.Max(0m, gross - nonTaxable - attendanceDeduction - sss - philHealth - pagIbig);

        Add(PayrollItemCodes.AttendanceDeduction, "Absence / Late / Undertime", attendanceDeduction, PayLineKind.Deduction);
        Add(PayrollItemCodes.SssEmployee, "SSS", sss, PayLineKind.Deduction);
        Add(PayrollItemCodes.PhilHealthEmployee, "PhilHealth", philHealth, PayLineKind.Deduction);
        Add(PayrollItemCodes.PagIbigEmployee, "Pag-IBIG", pagIbig, PayLineKind.Deduction);
        Add(PayrollItemCodes.Tax, "Withholding Tax", ComputeTax(taxable, rules.TaxBrackets), PayLineKind.Deduction);
        foreach (CompanyItemRule item in items.Where(i => !i.IsEarning))
        {
            Add(item.Code, item.Name, ItemAmount(item), PayLineKind.Deduction);
        }
        foreach (LoanInstallment loan in rules.Loans.Where(l => l.EmployeeId == employee.DatabaseId))
        {
            Add(loan.Code, loan.Label, loan.Amount, PayLineKind.Deduction, loan.DeductionId);
        }
        Add(PayrollItemCodes.SssEmployer, "SSS (employer)", sssEmployer, PayLineKind.Employer);
        Add(PayrollItemCodes.PhilHealthEmployer, "PhilHealth (employer)", philHealthEmployer, PayLineKind.Employer);
        Add(PayrollItemCodes.PagIbigEmployer, "Pag-IBIG (employer)", pagIbigEmployer, PayLineKind.Employer);

        return new PayrollResult(period, Money(dailyRate), basicEarned, lines);
    }

    public static bool IsRestDay(EmployeeRecord employee, DateOnly date) =>
        employee.WorkingDays.Length == 7 && !employee.WorkingDays[(int)date.DayOfWeek];

    private static decimal DayMultiplier(bool isRestDay, HolidayType? holiday, SettingsSnapshot s) => (isRestDay, holiday) switch
    {
        (false, null) => 1m,
        (false, HolidayType.Regular) => s[PayrollSettingCatalog.RegularHolidayMultiplier],
        (false, _) => s[PayrollSettingCatalog.SpecialHolidayMultiplier],
        (true, null) => s[PayrollSettingCatalog.RestDayMultiplier],
        (true, HolidayType.Regular) => s[PayrollSettingCatalog.RegularHolidayRestDayMultiplier],
        _ => s[PayrollSettingCatalog.SpecialHolidayRestDayMultiplier]
    };

    /// <summary>Days of holiday pay for a daily worker who did not work the holiday, or worked only part of it.</summary>
    private static decimal UnworkedHolidayDays(EmployeeRecord employee, List<WorkDay> days, PayrollRules rules)
    {
        if (days.All(d => d.Worked == 0m))
        {
            return 0m;
        }

        decimal total = 0m;
        foreach (var (date, type) in rules.Holidays.Where(h => h.Key >= rules.Period.Start && h.Key <= rules.Period.End))
        {
            bool rest = IsRestDay(employee, date);
            decimal worked = days.Where(d => DateOnly.FromDateTime(d.Record.Date) == date).Sum(d => d.Worked);
            bool paid = rules.Settings[type == HolidayType.Regular
                ? PayrollSettingCatalog.PayUnworkedRegularHoliday
                : PayrollSettingCatalog.PayUnworkedSpecialHoliday] == 1m;

            // A special holiday on a rest day is an ordinary day off; a regular holiday is paid either way.
            if (paid && (!rest || (type == HolidayType.Regular && worked == 0m)))
            {
                total += Math.Max(0m, 1m - worked);
            }
        }
        return total;
    }

    private static int UnrecordedWorkingDays(EmployeeRecord employee, List<WorkDay> days, PayrollPeriod period)
    {
        HashSet<DateOnly> recorded = days.Select(d => DateOnly.FromDateTime(d.Record.Date)).ToHashSet();
        return Enumerable.Range(0, period.End.DayNumber - period.Start.DayNumber + 1)
            .Select(period.Start.AddDays)
            .Count(d => !recorded.Contains(d) && !IsRestDay(employee, d));
    }

    public static decimal ComputeTax(decimal taxable, IReadOnlyList<TaxBracketEntity> brackets)
    {
        TaxBracketEntity? bracket = brackets
            .Where(b => b.BracketFrom <= taxable)
            .MaxBy(b => b.BracketFrom);
        return bracket is null ? 0m : Money(bracket.BaseTax + bracket.Rate * (taxable - bracket.BracketFrom));
    }

    /// <summary>Full monthly employee and employer shares for a salary.</summary>
    public static (decimal Employee, decimal Employer) MonthlyContribution(
        string type,
        decimal monthlySalary,
        IReadOnlyList<ContributionRateEntity> rates)
    {
        ContributionRateEntity? rate = rates
            .Where(r => r.ContributionType == type && r.SalaryFrom <= monthlySalary)
            .MaxBy(r => r.SalaryFrom);
        if (rate is null || monthlySalary <= 0m)
        {
            return (0m, 0m);
        }

        return rate.RateType == "PERCENT"
            ? (Money(monthlySalary * rate.EmployeeShare), Money(monthlySalary * rate.EmployerShare))
            : (rate.EmployeeShare, rate.EmployerShare);
    }

    private static (decimal Employee, decimal Employer) Contribution(
        PayrollRules rules,
        string type,
        string code,
        decimal monthlySalary,
        bool enrolled,
        decimal? customEmployeeAmount)
    {
        string frequency = rules.ContributionFrequencies.GetValueOrDefault(code, "EVERY_PERIOD");
        if (!enrolled || !AppliesOn(frequency, rules.Period.Cutoff))
        {
            return (0m, 0m);
        }

        var (employee, employer) = MonthlyContribution(type, monthlySalary, rules.ContributionRates);
        employee = customEmployeeAmount ?? employee;
        return frequency == "EVERY_PERIOD"
            ? (HalfOf(employee, rules.Period.Cutoff), HalfOf(employer, rules.Period.Cutoff))
            : (Money(employee), Money(employer));
    }

    /// <summary>Unrounded pay lost to absences, lates, and undertime. Lost time on a premium day is valued at that day's rate.</summary>
    private static decimal AttendanceLoss(
        IReadOnlyList<WorkDay> days,
        bool isDaily,
        decimal dailyRate,
        decimal hourlyRate,
        SettingsSnapshot s,
        Func<WorkDay, decimal> rate)
    {
        decimal grace = s[PayrollSettingCatalog.GracePeriodMinutes];
        decimal late = days.Where(d => d.Record.LateMinutes > grace).Sum(d => d.Record.LateMinutes * rate(d));

        // On a partial day the missing time is already unpaid through DaysWorked, so only full days add undertime.
        decimal undertime = days.Where(d => d.Worked >= 1m).Sum(d => d.Record.UndertimeMinutes * rate(d));

        // Daily staff are simply not paid for absent days. Nobody is absent on a rest day or a holiday.
        decimal absentDays = isDaily
            ? 0m
            : days.Where(d => !d.IsRestDay && d.Holiday is null && !d.Record.IsUnconfirmed).Sum(d => 1m - d.Worked);

        return absentDays * dailyRate
            + late / 60m * hourlyRate * s[PayrollSettingCatalog.LateMultiplier]
            + undertime / 60m * hourlyRate * s[PayrollSettingCatalog.UndertimeMultiplier];
    }

    private static decimal DaysWorked(AttendanceRecord day) =>
        day.DaysWorked is { } worked
            ? Math.Clamp(worked, 0m, 1m)
            : day.Status.Equals("Absent", StringComparison.OrdinalIgnoreCase) || day.IsUnconfirmed ? 0m : 1m;

    private static bool AppliesOn(string frequency, int cutoff) => frequency switch
    {
        "FIRST_CUTOFF" => cutoff == 1,
        "SECOND_CUTOFF" => cutoff == 2,
        _ => true
    };

    private static bool IsEligible(CompanyItemRule item, EmployeeRecord employee, bool isDaily) => item.Eligibility switch
    {
        "MONTHLY" => !isDaily,
        "DAILY" => isDaily,
        "SELECTED" => employee.DatabaseId is { } id && item.EmployeeIds.Contains(id),
        _ => true
    };

    /// <summary>Splits a monthly amount in two so both cutoffs add up to the exact total.</summary>
    private static decimal HalfOf(decimal monthly, int cutoff)
    {
        decimal total = Money(monthly);
        decimal first = Money(total / 2m);
        return cutoff == 1 ? first : total - first;
    }

    private static decimal Money(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
