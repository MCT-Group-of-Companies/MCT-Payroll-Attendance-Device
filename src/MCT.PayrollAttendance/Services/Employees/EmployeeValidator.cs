using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Services.Employees;

public sealed record ValidatedEmployeeInput(
    string EmployeeCode,
    string EmployeeName,
    string? Email,
    string Status,
    string Shift,
    string SalaryType,
    decimal BasicSalary,
    DateOnly DateHired,
    string WorkingDays,
    bool HasSss,
    decimal SssAmount,
    bool HasPhilHealth,
    decimal PhilHealthAmount,
    bool HasPagIbig,
    decimal PagIbigAmount,
    bool HasCashBond,
    decimal CashBondAmount,
    bool HasOthers,
    decimal OthersAmount,
    bool HasWithholdingTax,
    decimal WithholdingTaxAmount);

/// <summary>
/// Backend domain validator and normalizer for employee create and update requests.
/// </summary>
public static class EmployeeValidator
{
    public const int MinCodeLength = 1;
    public const int MaxCodeLength = 50;
    public const int MinNameLength = 2;
    public const int MaxNameLength = 100;
    public const int MaxEmailLength = 100;

    public static bool TryValidateCreate(
        CreateEmployeeRequest request,
        DateOnly localToday,
        out ValidatedEmployeeInput? validated,
        out string? errorMessage,
        bool requireEmail = false,
        bool requireEmployeeCode = false)
    {
        return TryValidateCore(
            request.EmployeeCode,
            requireEmployeeCode,
            request.EmployeeName,
            request.Email,
            requireEmail,
            request.Status,
            allowResignedOrTerminated: true,
            request.Shift,
            request.SalaryType,
            request.BasicSalary,
            request.DateHired ?? localToday,
            request.WorkingDays,
            request.HasSss,
            request.SssAmount,
            request.HasPhilHealth,
            request.PhilHealthAmount,
            request.HasPagIbig,
            request.PagIbigAmount,
            request.HasCashBond,
            request.CashBondAmount,
            request.HasOthers,
            request.OthersAmount,
            request.HasWithholdingTax,
            request.WithholdingTaxAmount,
            localToday,
            out validated,
            out errorMessage);
    }

    public static bool TryValidateUpdate(
        UpdateEmployeeRequest request,
        DateOnly localToday,
        out ValidatedEmployeeInput? validated,
        out string? errorMessage,
        bool requireEmail = false,
        bool requireEmployeeCode = true)
    {
        return TryValidateCore(
            request.EmployeeCode,
            requireEmployeeCode,
            request.EmployeeName,
            request.Email,
            requireEmail,
            request.Status,
            allowResignedOrTerminated: true,
            request.Shift,
            request.SalaryType,
            request.BasicSalary,
            request.DateHired ?? localToday,
            request.WorkingDays,
            request.HasSss,
            request.SssAmount,
            request.HasPhilHealth,
            request.PhilHealthAmount,
            request.HasPagIbig,
            request.PagIbigAmount,
            request.HasCashBond,
            request.CashBondAmount,
            request.HasOthers,
            request.OthersAmount,
            request.HasWithholdingTax,
            request.WithholdingTaxAmount,
            localToday,
            out validated,
            out errorMessage);
    }

    public static bool TryValidateFields(
        string? rawEmployeeCode,
        bool requireEmployeeCode,
        string? rawName,
        string? rawEmail,
        bool requireEmail,
        string? rawStatus,
        bool allowResignedOrTerminated,
        string? rawShift,
        string? rawSalaryType,
        decimal rawBasicSalary,
        DateOnly dateHired,
        string? rawWorkingDays,
        bool hasSss,
        decimal sssAmount,
        bool hasPhilHealth,
        decimal philHealthAmount,
        bool hasPagIbig,
        decimal pagIbigAmount,
        bool hasCashBond,
        decimal cashBondAmount,
        bool hasOthers,
        decimal othersAmount,
        bool hasWithholdingTax,
        decimal withholdingTaxAmount,
        DateOnly localToday,
        out ValidatedEmployeeInput? validated,
        out string? errorMessage)
    {
        return TryValidateCore(
            rawEmployeeCode,
            requireEmployeeCode,
            rawName,
            rawEmail,
            requireEmail,
            rawStatus,
            allowResignedOrTerminated,
            rawShift,
            rawSalaryType,
            rawBasicSalary,
            dateHired,
            rawWorkingDays,
            hasSss,
            sssAmount,
            hasPhilHealth,
            philHealthAmount,
            hasPagIbig,
            pagIbigAmount,
            hasCashBond,
            cashBondAmount,
            hasOthers,
            othersAmount,
            hasWithholdingTax,
            withholdingTaxAmount,
            localToday,
            out validated,
            out errorMessage);
    }

    public static bool TryNormalizeEmployeeCode(
        string? rawCode,
        bool required,
        out string normalizedCode,
        out string? errorMessage)
    {
        normalizedCode = string.Empty;
        if (ContainsControlChars(rawCode))
        {
            errorMessage = "Employee Code contains unsupported control characters.";
            return false;
        }

        string trimmed = (rawCode ?? string.Empty).Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(trimmed))
        {
            if (required)
            {
                errorMessage = "Employee Code is required.";
                return false;
            }

            errorMessage = null;
            return true;
        }

        if (trimmed.Length < MinCodeLength)
        {
            errorMessage = $"Employee Code must be at least {MinCodeLength} character.";
            return false;
        }

        if (trimmed.Length > MaxCodeLength)
        {
            errorMessage = $"Employee Code must be {MaxCodeLength} characters or fewer.";
            return false;
        }

        foreach (char c in trimmed)
        {
            if (!char.IsLetterOrDigit(c) && c != '-' && c != '_')
            {
                errorMessage = "Employee Code may only contain letters, digits, '-' and '_' (no spaces or commas).";
                return false;
            }
        }

        normalizedCode = trimmed;
        errorMessage = null;
        return true;
    }

    private static bool TryValidateCore(
        string? rawEmployeeCode,
        bool requireEmployeeCode,
        string? rawName,
        string? rawEmail,
        bool requireEmail,
        string? rawStatus,
        bool allowResignedOrTerminated,
        string? rawShift,
        string? rawSalaryType,
        decimal rawBasicSalary,
        DateOnly dateHired,
        string? rawWorkingDays,
        bool hasSss,
        decimal sssAmount,
        bool hasPhilHealth,
        decimal philHealthAmount,
        bool hasPagIbig,
        decimal pagIbigAmount,
        bool hasCashBond,
        decimal cashBondAmount,
        bool hasOthers,
        decimal othersAmount,
        bool hasWithholdingTax,
        decimal withholdingTaxAmount,
        DateOnly localToday,
        out ValidatedEmployeeInput? validated,
        out string? errorMessage)
    {
        validated = null;

        if (!TryNormalizeEmployeeCode(rawEmployeeCode, requireEmployeeCode, out string normalizedCode, out errorMessage))
        {
            return false;
        }

        if (ContainsControlChars(rawName))
        {
            errorMessage = "Full Name contains unsupported control characters.";
            return false;
        }

        string name = (rawName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            errorMessage = "Full Name is required.";
            return false;
        }

        if (name.Length < MinNameLength || name.Length > MaxNameLength)
        {
            errorMessage = $"Full Name must be between {MinNameLength} and {MaxNameLength} characters.";
            return false;
        }

        string? normalizedEmail = null;
        if (string.IsNullOrWhiteSpace(rawEmail))
        {
            if (requireEmail)
            {
                errorMessage = "Email Address is required.";
                return false;
            }
        }
        else
        {
            if (ContainsControlChars(rawEmail))
            {
                errorMessage = "Email Address contains unsupported control characters.";
                return false;
            }

            string candidateEmail = rawEmail.Trim().ToLowerInvariant();
            if (candidateEmail.Length > MaxEmailLength)
            {
                errorMessage = $"Email Address must be {MaxEmailLength} characters or fewer.";
                return false;
            }

            string? emailError = AuthInputValidator.ValidateEmail(candidateEmail);
            if (!string.IsNullOrEmpty(emailError))
            {
                errorMessage = emailError;
                return false;
            }

            normalizedEmail = candidateEmail;
        }

        string statusUpper = (rawStatus ?? "ACTIVE").Trim().ToUpperInvariant();
        bool validStatus = allowResignedOrTerminated
            ? statusUpper is "ACTIVE" or "INACTIVE" or "RESIGNED" or "TERMINATED"
            : statusUpper is "ACTIVE" or "INACTIVE";
        if (!validStatus)
        {
            errorMessage = allowResignedOrTerminated
                ? "Status must be Active, Inactive, Resigned, or Terminated."
                : "Status must be Active or Inactive.";
            return false;
        }

        string shiftUpper = (rawShift ?? string.Empty).Trim().ToUpperInvariant();
        if (shiftUpper is not ("MORNING" or "NIGHT"))
        {
            errorMessage = "Shift must be Morning or Night.";
            return false;
        }

        string salaryType = string.Equals(rawSalaryType?.Trim(), "DAILY", StringComparison.OrdinalIgnoreCase)
            ? "DAILY"
            : "MONTHLY";

        decimal basicSalary = Math.Round(rawBasicSalary, 2, MidpointRounding.AwayFromZero);
        if (basicSalary <= 0m)
        {
            errorMessage = "Basic Salary must be greater than 0.";
            return false;
        }

        if (dateHired > localToday)
        {
            errorMessage = "Date Hired cannot be in the future.";
            return false;
        }

        string workingDays = (rawWorkingDays ?? string.Empty).Trim();
        if (!IsValidWorkingDays(workingDays))
        {
            errorMessage = "Select at least one working day (Sunday through Saturday).";
            return false;
        }

        if (!TryNormalizeBenefit("SSS", hasSss, sssAmount, out decimal normalizedSss, out errorMessage)
            || !TryNormalizeBenefit("PhilHealth", hasPhilHealth, philHealthAmount, out decimal normalizedPhilHealth, out errorMessage)
            || !TryNormalizeBenefit("Pag-IBIG", hasPagIbig, pagIbigAmount, out decimal normalizedPagIbig, out errorMessage)
            || !TryNormalizeBenefit("CashBond", hasCashBond, cashBondAmount, out decimal normalizedCashBond, out errorMessage)
            || !TryNormalizeBenefit("Others", hasOthers, othersAmount, out decimal normalizedOthers, out errorMessage)
            || !TryNormalizeBenefit("Withholding Tax", hasWithholdingTax, withholdingTaxAmount, out decimal normalizedWithholdingTax, out errorMessage))
        {
            return false;
        }

        validated = new ValidatedEmployeeInput(
            EmployeeCode: normalizedCode,
            EmployeeName: name,
            Email: normalizedEmail,
            Status: statusUpper,
            Shift: shiftUpper,
            SalaryType: salaryType,
            BasicSalary: basicSalary,
            DateHired: dateHired,
            WorkingDays: workingDays,
            HasSss: hasSss,
            SssAmount: normalizedSss,
            HasPhilHealth: hasPhilHealth,
            PhilHealthAmount: normalizedPhilHealth,
            HasPagIbig: hasPagIbig,
            PagIbigAmount: normalizedPagIbig,
            HasCashBond: hasCashBond,
            CashBondAmount: normalizedCashBond,
            HasOthers: hasOthers,
            OthersAmount: normalizedOthers,
            HasWithholdingTax: hasWithholdingTax,
            WithholdingTaxAmount: normalizedWithholdingTax);

        errorMessage = null;
        return true;
    }

    private static bool TryNormalizeBenefit(
        string label,
        bool isEnabled,
        decimal rawAmount,
        out decimal normalizedAmount,
        out string? errorMessage)
    {
        if (!isEnabled)
        {
            normalizedAmount = 0m;
            errorMessage = null;
            return true;
        }

        decimal rounded = Math.Round(rawAmount, 2, MidpointRounding.AwayFromZero);
        if (rounded < 0m)
        {
            normalizedAmount = 0m;
            errorMessage = $"{label} amount cannot be negative.";
            return false;
        }

        normalizedAmount = rounded;
        errorMessage = null;
        return true;
    }

    public static bool IsValidWorkingDays(string? workingDays)
    {
        if (string.IsNullOrEmpty(workingDays) || workingDays.Length != 7)
        {
            return false;
        }

        bool hasOne = false;
        foreach (char c in workingDays)
        {
            if (c == '1')
            {
                hasOne = true;
            }
            else if (c != '0')
            {
                return false;
            }
        }

        return hasOne;
    }

    public static bool ContainsControlChars(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        foreach (char c in value)
        {
            if (char.IsControl(c))
            {
                return true;
            }
        }

        return false;
    }
}
