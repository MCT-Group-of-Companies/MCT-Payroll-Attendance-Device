namespace MCT.PayrollAttendance.Services.Admin;

/// <summary>
/// Backend validator for company management inputs.
/// </summary>
public static class CompanyValidator
{
    public const int MaxCompanyNameLength = 50;

    public static bool TryValidateCompanyId(long companyId, out string? errorMessage)
    {
        if (companyId <= 0)
        {
            errorMessage = "A valid company ID is required.";
            return false;
        }

        errorMessage = null;
        return true;
    }

    public static bool TryValidateCompanyName(
        string? companyName,
        out string normalizedName,
        out string? errorMessage)
    {
        if (companyName is not null && companyName.Any(char.IsControl))
        {
            normalizedName = string.Empty;
            errorMessage = "Company name contains invalid control characters.";
            return false;
        }

        normalizedName = (companyName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedName))
        {
            errorMessage = "Company name is required.";
            return false;
        }

        if (normalizedName.Length > MaxCompanyNameLength)
        {
            errorMessage = $"Company name must not exceed {MaxCompanyNameLength} characters.";
            return false;
        }

        errorMessage = null;
        return true;
    }
}
