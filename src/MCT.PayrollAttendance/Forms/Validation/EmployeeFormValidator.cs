using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Employees;

namespace MCT.PayrollAttendance.Forms.Validation;

public sealed record EmployeeFormInput(
    string FullName,
    string? Email,
    string Company,
    string Shift,
    string Status,
    decimal BasicSalary,
    DateOnly DateHired,
    bool[] WorkingDays,
    bool HasSss,
    decimal SssAmount,
    bool HasPhilHealth,
    decimal PhilHealthAmount,
    bool HasPagIbig,
    decimal PagIbigAmount,
    bool HasCashBond,
    decimal CashBondAmount,
    bool HasOthers,
    decimal OthersAmount);

public sealed record EmployeeFormValidationResult(
    bool IsValid,
    string? FullNameError,
    string? EmailError,
    string? CompanyError,
    string? ShiftError,
    string? StatusError,
    string? BasicSalaryError,
    string? DateHiredError,
    string? WorkingDaysError,
    string? SssAmountError,
    string? PhilHealthAmountError,
    string? PagIbigAmountError,
    string? CashBondAmountError,
    string? OthersAmountError,
    EmployeeFormInput? Input);

/// <summary>
/// Frontend input validator for Add and Edit Employee forms before any database call.
/// </summary>
public static class EmployeeFormValidator
{
    public static EmployeeFormValidationResult Validate(
        string? rawFullName,
        string? rawEmail,
        string? selectedCompany,
        string? selectedShift,
        string? selectedStatus,
        string? rawBasicSalary,
        DateOnly dateHired,
        bool[]? workingDays,
        bool hasSss,
        string? rawSssAmount,
        bool hasPhilHealth,
        string? rawPhilHealthAmount,
        bool hasPagIbig,
        string? rawPagIbigAmount,
        bool hasCashBond,
        string? rawCashBondAmount,
        bool hasOthers,
        string? rawOthersAmount,
        bool isEditMode = false,
        DateOnly? localTodayOverride = null)
    {
        DateOnly localToday = localTodayOverride ?? DateOnly.FromDateTime(DateTime.Today);

        string? fullNameError = ValidateFullName(rawFullName, out string normalizedName);
        string? emailError = ValidateOptionalEmail(rawEmail, out string? normalizedEmail);
        string? companyError = string.IsNullOrWhiteSpace(selectedCompany) ? "Company is required." : null;
        string? shiftError = ValidateShift(selectedShift, out string normalizedShift);
        string? statusError = ValidateStatus(selectedStatus, isEditMode, out string normalizedStatus);
        string? salaryError = ValidateBasicSalary(rawBasicSalary, out decimal parsedSalary);
        string? dateHiredError = dateHired > localToday ? "Date Hired cannot be in the future." : null;
        string? workingDaysError = ValidateWorkingDays(workingDays, out bool[] normalizedDays);

        string? sssError = ValidateBenefitAmount("SSS", hasSss, rawSssAmount, out decimal sssAmount);
        string? philHealthError = ValidateBenefitAmount("PhilHealth", hasPhilHealth, rawPhilHealthAmount, out decimal philHealthAmount);
        string? pagIbigError = ValidateBenefitAmount("Pag-IBIG", hasPagIbig, rawPagIbigAmount, out decimal pagIbigAmount);
        string? cashBondError = ValidateBenefitAmount("CashBond", hasCashBond, rawCashBondAmount, out decimal cashBondAmount);
        string? othersError = ValidateBenefitAmount("Others", hasOthers, rawOthersAmount, out decimal othersAmount);

        bool isValid = fullNameError is null
            && emailError is null
            && companyError is null
            && shiftError is null
            && statusError is null
            && salaryError is null
            && dateHiredError is null
            && workingDaysError is null
            && sssError is null
            && philHealthError is null
            && pagIbigError is null
            && cashBondError is null
            && othersError is null;

        EmployeeFormInput? input = isValid
            ? new EmployeeFormInput(
                FullName: normalizedName,
                Email: normalizedEmail,
                Company: selectedCompany!.Trim(),
                Shift: normalizedShift,
                Status: normalizedStatus,
                BasicSalary: parsedSalary,
                DateHired: dateHired,
                WorkingDays: normalizedDays,
                HasSss: hasSss,
                SssAmount: sssAmount,
                HasPhilHealth: hasPhilHealth,
                PhilHealthAmount: philHealthAmount,
                HasPagIbig: hasPagIbig,
                PagIbigAmount: pagIbigAmount,
                HasCashBond: hasCashBond,
                CashBondAmount: cashBondAmount,
                HasOthers: hasOthers,
                OthersAmount: othersAmount)
            : null;

        return new EmployeeFormValidationResult(
            isValid,
            fullNameError,
            emailError,
            companyError,
            shiftError,
            statusError,
            salaryError,
            dateHiredError,
            workingDaysError,
            sssError,
            philHealthError,
            pagIbigError,
            cashBondError,
            othersError,
            input);
    }

    private static string? ValidateFullName(string? raw, out string normalized)
    {
        if (EmployeeValidator.ContainsControlChars(raw))
        {
            normalized = string.Empty;
            return "Full Name contains unsupported control characters.";
        }

        normalized = (raw ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return "Full Name is required.";
        }

        if (normalized.Length < EmployeeValidator.MinNameLength || normalized.Length > EmployeeValidator.MaxNameLength)
        {
            return $"Full Name must be between {EmployeeValidator.MinNameLength} and {EmployeeValidator.MaxNameLength} characters.";
        }

        return null;
    }

    private static string? ValidateOptionalEmail(string? raw, out string? normalized)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            normalized = null;
            return null;
        }

        if (EmployeeValidator.ContainsControlChars(raw))
        {
            normalized = null;
            return "Email Address contains unsupported control characters.";
        }

        string trimmed = raw.Trim().ToLowerInvariant();
        if (trimmed.Length > EmployeeValidator.MaxEmailLength)
        {
            normalized = null;
            return $"Email Address must be {EmployeeValidator.MaxEmailLength} characters or fewer.";
        }

        string? error = AuthInputValidator.ValidateEmail(trimmed);
        if (!string.IsNullOrEmpty(error))
        {
            normalized = null;
            return error;
        }

        normalized = trimmed;
        return null;
    }

    private static string? ValidateShift(string? raw, out string normalized)
    {
        string trimmed = (raw ?? string.Empty).Trim();
        if (trimmed.Equals("Morning", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "Morning";
            return null;
        }

        if (trimmed.Equals("Night", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "Night";
            return null;
        }

        normalized = string.Empty;
        return "Shift is required (Morning or Night).";
    }

    private static string? ValidateStatus(string? raw, bool isEditMode, out string normalized)
    {
        string trimmed = (raw ?? string.Empty).Trim();
        if (trimmed.Equals("Active", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "Active";
            return null;
        }

        if (trimmed.Equals("Inactive", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "Inactive";
            return null;
        }

        if (isEditMode && trimmed.Equals("Resigned", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "Resigned";
            return null;
        }

        if (isEditMode && trimmed.Equals("Terminated", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "Terminated";
            return null;
        }

        normalized = string.Empty;
        return isEditMode
            ? "Status must be Active, Inactive, Resigned, or Terminated."
            : "Status must be Active or Inactive.";
    }

    private static string? ValidateBasicSalary(string? raw, out decimal parsed)
    {
        if (!decimal.TryParse((raw ?? string.Empty).Trim(), out decimal value))
        {
            parsed = 0m;
            return "Enter a valid Basic Salary greater than 0.";
        }

        decimal rounded = Math.Round(value, 2, MidpointRounding.AwayFromZero);
        if (rounded <= 0m)
        {
            parsed = 0m;
            return "Basic Salary must be greater than 0.";
        }

        parsed = rounded;
        return null;
    }

    private static string? ValidateWorkingDays(bool[]? workingDays, out bool[] normalized)
    {
        if (workingDays is not { Length: 7 } || !workingDays.Any(d => d))
        {
            normalized = new bool[7];
            return "Select at least one working day.";
        }

        normalized = (bool[])workingDays.Clone();
        return null;
    }

    private static string? ValidateBenefitAmount(string label, bool isChecked, string? raw, out decimal amount)
    {
        if (!isChecked)
        {
            amount = 0m;
            return null;
        }

        if (!decimal.TryParse((raw ?? string.Empty).Trim(), out decimal value) || value < 0m)
        {
            amount = 0m;
            return $"{label} amount must be >= 0.";
        }

        amount = Math.Round(value, 2, MidpointRounding.AwayFromZero);
        return null;
    }
}
