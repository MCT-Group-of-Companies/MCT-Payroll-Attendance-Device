namespace MCT.PayrollAttendance.Services.Payroll;

/// <summary>The deductions each employee has a setting for in every company they work in.</summary>
public static class DeductionTypes
{
    public const string Sss = "SSS";
    public const string PhilHealth = "PHILHEALTH";
    public const string PagIbig = "PAGIBIG";
    public const string Tax = "TAX";

    public static readonly string[] Contributions = [Sss, PhilHealth, PagIbig];

    public static readonly string[] All = [.. Contributions, Tax];

    public static string Label(string type) => type switch
    {
        Sss => "SSS",
        PhilHealth => "PhilHealth",
        PagIbig => "Pag-IBIG",
        Tax => "Withholding tax",
        _ => type
    };

    public static string Labels(IEnumerable<string> types) => string.Join(", ", types.Select(Label));
}

public static class DeductionModes
{
    /// <summary>The company's dated rates. For tax, the tax table.</summary>
    public const string CompanyRate = "COMPANY_RATE";

    /// <summary>A typed monthly amount for the employee's share.</summary>
    public const string Custom = "CUSTOM";

    /// <summary>Nothing is deducted. For tax, the employee is exempt.</summary>
    public const string NotEnrolled = "NOT_ENROLLED";

    public static readonly string[] All = [CompanyRate, Custom, NotEnrolled];

    public static string Label(string type, string mode) => (mode, type == DeductionTypes.Tax) switch
    {
        (CompanyRate, true) => "Tax table",
        (CompanyRate, false) => "Company rate",
        (NotEnrolled, true) => "Exempt",
        (NotEnrolled, false) => "Not enrolled",
        _ => "Custom amount"
    };
}

/// <summary>How one company's rule applies to one employee. The amount is monthly and only used with a custom amount.</summary>
public sealed record DeductionSetting(string Mode, decimal? CustomAmount = null)
{
    public bool IsEnrolled => Mode != DeductionModes.NotEnrolled;
}

public enum OtherCutoffState
{
    /// <summary>No attendance and no payroll, such as a company that started mid month.</summary>
    NothingRecorded,
    Open,
    Approved,
    Released
}

/// <summary>What one employee was taxed on in a saved cutoff. Null means it was saved before this was kept.</summary>
public sealed record CutoffTaxable(long EmployeeId, string EmployeeCode, string EmployeeName, decimal? Taxable);

/// <summary>The other cutoff of the same month. Only loaded when the whole month's tax is taken on the second cutoff.</summary>
public sealed record OtherCutoff(PayrollPeriod Period, OtherCutoffState State, IReadOnlyList<CutoffTaxable> Taxable)
{
    public bool IsSaved => State is OtherCutoffState.Approved or OtherCutoffState.Released;

    /// <summary>True when the first cutoff's taxable pay is final, or there was none, so the month's tax can be worked out.</summary>
    public bool IsReady => State == OtherCutoffState.NothingRecorded || (IsSaved && Taxable.All(t => t.Taxable is not null));

    public decimal TaxableOf(long? employeeId) => Taxable.FirstOrDefault(t => t.EmployeeId == employeeId)?.Taxable ?? 0m;
}
