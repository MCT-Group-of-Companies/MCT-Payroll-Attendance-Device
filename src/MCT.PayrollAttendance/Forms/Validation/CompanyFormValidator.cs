namespace MCT.PayrollAttendance.Forms.Validation;

public sealed record CompanyFormValidationResult(
    bool IsValid,
    string? CompanyNameError,
    string NormalizedCompanyName);

/// <summary>
/// Independent frontend input validator for company editor dialogs providing inline UI feedback.
/// </summary>
public static class CompanyFormValidator
{
    public const int MaxCompanyNameLength = 50;

    public static CompanyFormValidationResult Validate(string? companyName)
    {
        string? error = ValidateCompanyName(companyName);
        string normalized = error is null && companyName is not null
            ? companyName.Trim()
            : string.Empty;

        return new CompanyFormValidationResult(error is null, error, normalized);
    }

    public static string? ValidateCompanyId(long companyId)
    {
        return companyId <= 0 ? "A valid company ID is required." : null;
    }

    public static string? ValidateCompanyName(string? companyName)
    {
        if (companyName is not null && companyName.Any(char.IsControl))
        {
            return "Company name contains invalid control characters.";
        }

        string trimmed = (companyName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return "Company name is required.";
        }

        if (trimmed.Length > MaxCompanyNameLength)
        {
            return $"Company name must not exceed {MaxCompanyNameLength} characters.";
        }

        return null;
    }
}
