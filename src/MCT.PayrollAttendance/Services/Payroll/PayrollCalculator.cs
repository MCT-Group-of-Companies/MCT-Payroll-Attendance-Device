using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Models;

namespace MCT.PayrollAttendance.Services.Payroll;

/// <summary>Manual edits made on the payroll screen. Null means "use the computed value".</summary>
public sealed record PayrollAdjustments(
    decimal? OvertimePay = null,
    decimal? AttendanceDeduction = null,
    decimal Bonus = 0m,
    int AdvanceDays = 0)
{
    public static PayrollAdjustments None { get; } = new();
}

public sealed record PayLine(string Label, decimal Amount, bool IsEarning);

public sealed record PayrollResult(
    PayrollPeriod Period,
    decimal DailyRate,
    decimal BasicPay,
    decimal Allowances,
    decimal OvertimePay,
    decimal AdvancePay,
    decimal Bonus,
    decimal AttendanceDeduction,
    decimal Sss,
    decimal PhilHealth,
    decimal PagIbig,
    decimal Tax,
    decimal CompanyDeductions,
    decimal EmployerContributions,
    IReadOnlyList<PayLine> Lines)
{
    public decimal GrossPay => BasicPay + Allowances + OvertimePay + AdvancePay + Bonus;
    public decimal Statutory => Sss + PhilHealth + PagIbig;
    public decimal TotalDeductions => Statutory + Tax + AttendanceDeduction + CompanyDeductions;
    public decimal NetPay => Math.Max(0m, GrossPay - TotalDeductions);
}

/// <summary>
/// The only place pay is computed. Payroll, payslips, deductions, and employee profiles all use this for one cutoff.
/// </summary>
public static class PayrollCalculator
{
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

        List<AttendanceRecord> days = attendance
            .Where(a => a.EmployeeId.Equals(employee.EmployeeId, StringComparison.OrdinalIgnoreCase))
            .Where(a => DateOnly.FromDateTime(a.Date) >= period.Start && DateOnly.FromDateTime(a.Date) <= period.End)
            .ToList();

        decimal basicPay = isDaily
            ? Money(dailyRate * days.Sum(DaysWorked))
            : HalfOf(employee.BasicSalary, period.Cutoff);

        decimal overtimeMinimum = s[PayrollSettingCatalog.OvertimeMinimumMinutes];
        decimal overtimeMinutes = days.Where(d => d.OvertimeMinutes >= overtimeMinimum).Sum(d => d.OvertimeMinutes);
        decimal overtimePay = Math.Max(0m, adjustments.OvertimePay
            ?? Money(overtimeMinutes / 60m * hourlyRate * s[PayrollSettingCatalog.OvertimeMultiplier]));

        decimal attendanceDeduction = Math.Max(0m, adjustments.AttendanceDeduction
            ?? ComputeAttendanceDeduction(days, isDaily, dailyRate, hourlyRate, s));

        decimal advancePay = Money(Math.Max(0, adjustments.AdvanceDays) * dailyRate);
        decimal bonus = Math.Max(0m, adjustments.Bonus);

        var lines = new List<PayLine>
        {
            new(isDaily ? "Basic Pay (days worked)" : "Basic Pay (semi-monthly)", basicPay, true)
        };

        decimal allowances = HalfOf(employee.Allowances, period.Cutoff);
        decimal nonTaxable = 0m;
        AddLine(lines, "Allowances", allowances, true);

        decimal companyDeductions = 0m;
        var deductionLines = new List<PayLine>();
        foreach (CompanyItemRule item in rules.Items)
        {
            if (!AppliesOn(item.Frequency, period.Cutoff) || !IsEligible(item, employee, isDaily))
            {
                continue;
            }

            decimal amount = Money(item.CalcMethod == "PERCENT_BASIC" ? basicPay * item.Amount : item.Amount);
            if (item.IsEarning)
            {
                allowances += amount;
                nonTaxable += item.IsTaxable ? 0m : amount;
                AddLine(lines, item.Name, amount, true);
            }
            else
            {
                companyDeductions += amount;
                AddLine(deductionLines, item.Name, amount, false);
            }
        }

        AddLine(lines, "Overtime Pay", overtimePay, true);
        AddLine(lines, "Advance Pay", advancePay, true);
        AddLine(lines, "Bonus / Adjustment", bonus, true);

        var (sss, sssEmployer) = Contribution(
            rules, "SSS", PayrollItemCodes.SssEmployee, monthlySalary, employee.HasSss, employee.SssAmount);
        var (philHealth, philHealthEmployer) = Contribution(
            rules, "PHILHEALTH", PayrollItemCodes.PhilHealthEmployee, monthlySalary, employee.HasPhilHealth, employee.PhilHealthAmount);
        var (pagIbig, pagIbigEmployer) = Contribution(
            rules, "PAGIBIG", PayrollItemCodes.PagIbigEmployee, monthlySalary, employee.HasPagIbig, employee.PagIbigAmount);

        decimal gross = basicPay + allowances + overtimePay + advancePay + bonus;
        decimal taxable = Math.Max(0m, gross - nonTaxable - attendanceDeduction - sss - philHealth - pagIbig);
        decimal tax = ComputeTax(taxable, rules.TaxBrackets);

        AddLine(lines, "Absence / Late / Undertime", attendanceDeduction, false);
        AddLine(lines, "SSS", sss, false);
        AddLine(lines, "PhilHealth", philHealth, false);
        AddLine(lines, "Pag-IBIG", pagIbig, false);
        AddLine(lines, "Withholding Tax", tax, false);
        lines.AddRange(deductionLines);

        return new PayrollResult(
            period,
            Money(dailyRate),
            basicPay,
            allowances,
            overtimePay,
            advancePay,
            bonus,
            attendanceDeduction,
            sss,
            philHealth,
            pagIbig,
            tax,
            companyDeductions,
            sssEmployer + philHealthEmployer + pagIbigEmployer,
            lines);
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

    private static decimal ComputeAttendanceDeduction(
        IReadOnlyList<AttendanceRecord> days,
        bool isDaily,
        decimal dailyRate,
        decimal hourlyRate,
        SettingsSnapshot s)
    {
        decimal grace = s[PayrollSettingCatalog.GracePeriodMinutes];
        decimal lateMinutes = days.Where(d => d.LateMinutes > grace).Sum(d => d.LateMinutes);

        // On a partial day the missing time is already unpaid through DaysWorked, so only full days add undertime.
        decimal undertimeMinutes = days.Where(d => DaysWorked(d) >= 1m).Sum(d => d.UndertimeMinutes);

        // Daily-rate employees are simply not paid for absent days.
        decimal absentDays = isDaily ? 0m : days.Where(d => !IsLeave(d)).Sum(d => 1m - DaysWorked(d));

        return Money(
            absentDays * dailyRate
            + lateMinutes / 60m * hourlyRate * s[PayrollSettingCatalog.LateMultiplier]
            + undertimeMinutes / 60m * hourlyRate * s[PayrollSettingCatalog.UndertimeMultiplier]);
    }

    private static decimal DaysWorked(AttendanceRecord day) =>
        day.DaysWorked is { } worked
            ? Math.Clamp(worked, 0m, 1m)
            : IsLeave(day) || day.Status.Equals("Absent", StringComparison.OrdinalIgnoreCase) ? 0m : 1m;

    private static bool IsLeave(AttendanceRecord day) =>
        day.Status.Equals("On Leave", StringComparison.OrdinalIgnoreCase);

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

    private static void AddLine(List<PayLine> lines, string label, decimal amount, bool isEarning)
    {
        if (amount != 0m)
        {
            lines.Add(new PayLine(label, amount, isEarning));
        }
    }

    /// <summary>Splits a monthly amount in two so both cutoffs add up to the exact total.</summary>
    private static decimal HalfOf(decimal monthly, int cutoff)
    {
        decimal total = Money(monthly);
        decimal first = Money(total / 2m);
        return cutoff == 1 ? first : total - first;
    }

    private static decimal Money(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
