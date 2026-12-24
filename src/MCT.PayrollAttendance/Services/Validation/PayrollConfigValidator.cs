namespace MCT.PayrollAttendance.Services.Validation;

/// <summary>
/// Shared frontend validation constants and helpers for payroll configuration and allowances.
/// </summary>
public static class PayrollConfigValidator
{
    public const decimal MaxMoneyValue = 10_000_000m;

    public static string? ValidateAllowanceRule(string? name, decimal defaultMonthlyAmount)
    {
        string? nameErr = FieldValidationRules.ValidateText(name, "Allowance Name", required: true, minLength: 1, maxLength: 80);
        if (nameErr is not null)
        {
            return nameErr;
        }

        if (defaultMonthlyAmount < 0m || defaultMonthlyAmount > MaxMoneyValue)
        {
            return "Default Monthly Amount (PHP) must be 0 or greater.";
        }

        return null;
    }
}
