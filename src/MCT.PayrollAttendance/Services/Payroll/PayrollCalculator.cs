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
    /// <summary>The pay that tax is computed on. Null for a payroll saved before this was kept.</summary>
    public decimal? TaxableIncome { get; init; }

    /// <summary>The month's tax waits for the first cutoff to be approved, so no tax line is shown yet.</summary>
    public bool IsTaxPending { get; init; }

    /// <summary>Deduction types with no saved setting. They are left out of the lines and must be fixed before approval.</summary>
    public IReadOnlyList<string> MissingSettings { get; init; } = [];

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
    public decimal OtherLoans => Sum(PayrollItemCodes.OtherDeduction) + Sum(PayrollItemCodes.CashBond);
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

        decimal dailyRate = employee.BasicSalary;
        decimal monthlySalary = dailyRate * s[PayrollSettingCatalog.WorkingDaysPerMonth];

        // An hour is worth the daily rate over the working hours of the shift used that day.
        decimal TimePay(WorkDay day, decimal minutes) => dailyRate * minutes / day.Record.ScheduledMinutes;

        // Unrounded pay lost to lates and undertime. Absent days are simply not paid.
        decimal TimeLost(IEnumerable<WorkDay> source, Func<WorkDay, decimal> rate)
        {
            List<WorkDay> lost = source.ToList();
            decimal grace = s[PayrollSettingCatalog.GracePeriodMinutes];
            decimal late = lost.Where(d => d.Record.LateMinutes > grace).Sum(d => TimePay(d, d.Record.LateMinutes) * rate(d));

            // On a partial day the missing time is already unpaid through DaysWorked, so only full days add undertime.
            decimal undertime = lost.Where(d => d.Worked >= 1m).Sum(d => TimePay(d, d.Record.UndertimeMinutes) * rate(d));
            return late * s[PayrollSettingCatalog.LateMultiplier] + undertime * s[PayrollSettingCatalog.UndertimeMultiplier];
        }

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

        // Rest day work is outside the normal days, so it is paid on its own line.
        decimal basicPay = Money(dailyRate * days.Where(d => !d.IsRestDay).Sum(d => d.Worked));
        decimal restDayPay = Money(dailyRate * days.Where(d => d.IsRestDay).Sum(d => d.Worked * d.Multiplier));
        decimal holidayPay = Money(dailyRate * (
            days.Where(d => !d.IsRestDay && d.Holiday is not null).Sum(d => d.Worked * (d.Multiplier - 1m))
            + UnworkedHolidayDays(employee, days, rules)));

        decimal overtimeMinimum = s[PayrollSettingCatalog.OvertimeMinimumMinutes];
        decimal overtimePay = Math.Max(0m, Money(adjustments.OvertimePay ?? days
            .Where(d => d.Record.OvertimeMinutes >= overtimeMinimum)
            .Sum(d => TimePay(d, d.Record.OvertimeMinutes) * (d.Multiplier > 1m
                ? d.Multiplier * s[PayrollSettingCatalog.PremiumOvertimeMultiplier]
                : s[PayrollSettingCatalog.OvertimeMultiplier]))));
        decimal nightDifferential = Money(days.Sum(d =>
            TimePay(d, d.Record.NightMinutes) * d.Multiplier * s[PayrollSettingCatalog.NightDifferentialRate]));

        decimal attendanceDeduction = Math.Max(0m, Money(adjustments.AttendanceDeduction
            ?? TimeLost(days, d => d.Multiplier)));

        // Only days not yet recorded can be advanced.
        decimal advancePay = Money(
            dailyRate * Math.Min(Math.Max(0, adjustments.AdvanceDays), UnrecordedWorkingDays(employee, days, period)));

        decimal basicLoss = adjustments.AttendanceDeduction is null
            ? Money(TimeLost(days.Where(d => !d.IsRestDay), _ => 1m))
            : attendanceDeduction;
        decimal basicEarned = Math.Max(0m, basicPay + advancePay - basicLoss);

        var lines = new List<PayLine>
        {
            new(PayrollItemCodes.Basic, "Basic Pay (days worked)", basicPay, PayLineKind.Earning)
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
            .Where(i => AppliesOn(i.Frequency, period.Cutoff) && IsEligible(i, employee))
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

        // Someone with no pay this cutoff owes no contributions and no tax for it.
        decimal gross = lines.Sum(l => l.Amount);
        (decimal, decimal) Contribution(string type, string code) => gross <= 0m
            ? (0m, 0m)
            : ContributionFor(rules, type, code, monthlySalary, rules.SettingOf(employee.DatabaseId, type));
        var (sss, sssEmployer) = Contribution(DeductionTypes.Sss, PayrollItemCodes.SssEmployee);
        var (philHealth, philHealthEmployer) = Contribution(DeductionTypes.PhilHealth, PayrollItemCodes.PhilHealthEmployee);
        var (pagIbig, pagIbigEmployer) = Contribution(DeductionTypes.PagIbig, PayrollItemCodes.PagIbigEmployee);
        var companyContributions = items.Where(i => i.IsContribution && gross > 0m).Select(i =>
        {
            var (own, employer) = MonthlyContribution(i.Code, monthlySalary, rules.ContributionRates);
            return (Item: i,
                Employee: ThisCutoff(own, i.Frequency, period.Cutoff),
                Employer: ThisCutoff(employer, i.Frequency, period.Cutoff));
        }).ToList();
        decimal companyBeforeTax = companyContributions.Where(c => !c.Item.IsTaxable).Sum(c => c.Employee);
        decimal taxable = Math.Max(0m, gross - nonTaxable - attendanceDeduction - sss - philHealth - pagIbig - companyBeforeTax);
        bool taxPending = rules.IsTaxOnSecondCutoff && period.Cutoff == 2 && rules.OtherCutoff is { IsReady: false };
        decimal tax = gross <= 0m || taxPending ? 0m : TaxFor(rules, taxable, employee.DatabaseId);

        Add(PayrollItemCodes.AttendanceDeduction, "Absence / Late / Undertime", attendanceDeduction, PayLineKind.Deduction);
        Add(PayrollItemCodes.SssEmployee, "SSS", sss, PayLineKind.Deduction);
        Add(PayrollItemCodes.PhilHealthEmployee, "PhilHealth", philHealth, PayLineKind.Deduction);
        Add(PayrollItemCodes.PagIbigEmployee, "Pag-IBIG", pagIbig, PayLineKind.Deduction);
        foreach (var c in companyContributions)
        {
            Add(c.Item.Code, c.Item.Name, c.Employee, PayLineKind.Deduction);
        }
        Add(PayrollItemCodes.Tax, "Withholding Tax", tax, PayLineKind.Deduction);
        foreach (CompanyItemRule item in items.Where(i => !i.IsEarning && !i.IsContribution))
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
        foreach (var c in companyContributions)
        {
            Add(PayrollItemCodes.EmployerShareOf(c.Item.Code), $"{c.Item.Name} (employer)", c.Employer, PayLineKind.Employer);
        }

        return new PayrollResult(period, Money(dailyRate), basicEarned, lines)
        {
            TaxableIncome = taxable,
            IsTaxPending = taxPending,
            MissingSettings = DeductionTypes.All.Where(t => rules.SettingOf(employee.DatabaseId, t) is null).ToList()
        };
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

    /// <summary>Days of holiday pay for someone who did not work the holiday, or worked only part of it.</summary>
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

    /// <summary>
    /// The whole month's tax, from the taxable pay of both cutoffs. The table is for half a month, so it is used on the
    /// average of the two and doubled.
    /// </summary>
    public static decimal ComputeMonthTax(decimal firstTaxable, decimal secondTaxable, IReadOnlyList<TaxBracketEntity> brackets) =>
        2m * ComputeTax((firstTaxable + secondTaxable) / 2m, brackets);

    private static decimal TaxFor(PayrollRules rules, decimal taxable, long? employeeId)
    {
        DeductionSetting? setting = rules.SettingOf(employeeId, DeductionTypes.Tax);
        string frequency = rules.ContributionFrequencies.GetValueOrDefault(PayrollItemCodes.Tax, "EVERY_PERIOD");
        if (setting is not { IsEnrolled: true } || !AppliesOn(frequency, rules.Period.Cutoff))
        {
            return 0m;
        }
        if (setting.CustomAmount is { } custom)
        {
            return ThisCutoff(custom, frequency, rules.Period.Cutoff);
        }
        return rules.IsTaxOnSecondCutoff
            ? ComputeMonthTax(rules.OtherCutoff?.TaxableOf(employeeId) ?? 0m, taxable, rules.TaxBrackets)
            : ComputeTax(taxable, rules.TaxBrackets);
    }

    private static (decimal Employee, decimal Employer) ContributionFor(
        PayrollRules rules,
        string type,
        string code,
        decimal monthlySalary,
        DeductionSetting? setting)
    {
        string frequency = rules.ContributionFrequencies.GetValueOrDefault(code, "EVERY_PERIOD");
        if (setting is not { IsEnrolled: true } || !AppliesOn(frequency, rules.Period.Cutoff))
        {
            return (0m, 0m);
        }

        var (employee, employer) = MonthlyContribution(type, monthlySalary, rules.ContributionRates);
        // A typed amount replaces the employee's share only. The employer still pays the company rate.
        return (ThisCutoff(setting.CustomAmount ?? employee, frequency, rules.Period.Cutoff),
            ThisCutoff(employer, frequency, rules.Period.Cutoff));
    }

    /// <summary>Half of a monthly amount when it is taken every payroll, or all of it when it is taken once a month.</summary>
    private static decimal ThisCutoff(decimal monthly, string frequency, int cutoff) =>
        frequency == "EVERY_PERIOD" ? HalfOf(monthly, cutoff) : Money(monthly);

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

    private static bool IsEligible(CompanyItemRule item, EmployeeRecord employee) =>
        item.Eligibility != "SELECTED" || (employee.DatabaseId is { } id && item.EmployeeIds.Contains(id));

    /// <summary>Splits a monthly amount in two so both cutoffs add up to the exact total.</summary>
    private static decimal HalfOf(decimal monthly, int cutoff)
    {
        decimal total = Money(monthly);
        decimal first = Money(total / 2m);
        return cutoff == 1 ? first : total - first;
    }

    private static decimal Money(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
