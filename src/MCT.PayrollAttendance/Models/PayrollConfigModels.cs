using System.Text.Json.Serialization;

namespace MCT.PayrollAttendance.Models;

public sealed record PayrollPeriodRecord(
    string PeriodId,
    string Label,
    DateTime StartDate,
    DateTime EndDate,
    DateTime PayDate,
    string CutoffType, // "15th" or "End of Month"
    string Status = "Open"); // "Open", "Processed", "Closed"

public sealed record AllowanceRuleRecord(
    string AllowanceId,
    string Name,
    decimal DefaultMonthlyAmount,
    bool IsTaxable,
    bool IsActive = true);

public sealed record PayrollConfiguration(
    // 1. Salary Computation Rules
    int WorkingDaysPerMonth = 22,
    int HoursPerDay = 8,
    int SemiMonthlyDivisor = 2,
    // 2. Payroll Schedules & Periods
    int FirstCutoffDay = 15,
    int SecondCutoffDay = 30,
    string DefaultPayFrequency = "Semi-Monthly (15th & End of Month)",
    // 3. Overtime, Late, and Undertime Rates
    decimal OvertimeRateMultiplier = 1.25m,
    decimal LateDeductionMultiplier = 1.0m,
    decimal UndertimeDeductionMultiplier = 1.0m,
    int GracePeriodMinutes = 5,
    string ShiftStart = "08:00",
    string ShiftEnd = "17:00",
    // 4. Deduction & Contribution Rates
    decimal SssEmployeeRate = 0.045m,
    decimal PhilHealthEmployeeRate = 0.025m,
    decimal PagIbigMonthlyFixed = 200m,
    // 5. Tax Computation Settings
    bool EnableWithholdingTax = true,
    decimal TaxExemptMonthlyThreshold = 20833m,
    decimal WithholdingTaxRate = 0.15m)
{
    public static PayrollConfiguration Default { get; } = new();
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DeductionCategory
{
    EmployeeLoan,
    CashAdvance,
    OtherCompanyDeduction
}

public sealed record EmployeeDeductionItem(
    string DeductionId,
    string EmployeeId,
    string EmployeeName,
    DeductionCategory Category,
    string Description,
    decimal AmountPerPeriod,
    decimal TotalBalance,
    bool IsActive = true,
    DateTime CreatedAt = default)
{
    [JsonIgnore]
    public string CategoryDisplay => Category switch
    {
        DeductionCategory.EmployeeLoan => "Employee Loan",
        DeductionCategory.CashAdvance => "Cash Advance",
        _ => "Other Deduction"
    };
}
