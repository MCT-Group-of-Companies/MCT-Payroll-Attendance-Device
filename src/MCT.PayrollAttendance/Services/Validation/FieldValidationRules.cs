using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Services.Validation;

public enum AppInputMode
{
    Text = 0,
    Integer = 1,
    Decimal = 2,
    Money = 3,
    Percentage = 4,
    Time24h = 5,
    Email = 6,
    Phone = 7,
    EmployeeCode = 8
}

/// <summary>
/// Shared client and server input sanitization and validation rules.
/// </summary>
public static partial class FieldValidationRules
{
    private static readonly string[] OptionalTimeFormats = ["HH:mm", "H:mm", "h:mm tt", "hh:mm tt"];
    private static readonly string[] Strict24hFormats = ["HH:mm", "H:mm"];

    /// <summary>
    /// Sanitizes numeric input (including pasted text), stripping invalid characters,
    /// disallowing leading zeros (e.g. "05" -> "5"), and capping decimal places.
    /// Empty string is preserved so users can clear fields while editing.
    /// </summary>
    public static string SanitizeNumericInput(string? raw, bool allowDecimal, int maxDecimals, bool allowNegative = false)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(raw.Length);
        bool hasSign = false;
        bool hasDot = false;
        int decimalsAfterDot = 0;

        foreach (char ch in raw)
        {
            if (ch == '-' && allowNegative && !hasSign && sb.Length == 0)
            {
                sb.Append(ch);
                hasSign = true;
                continue;
            }

            if (char.IsDigit(ch))
            {
                if (hasDot)
                {
                    if (maxDecimals > 0 && decimalsAfterDot >= maxDecimals)
                    {
                        continue;
                    }
                    decimalsAfterDot++;
                }
                sb.Append(ch);
                continue;
            }

            if (ch == '.' && allowDecimal && maxDecimals > 0 && !hasDot)
            {
                if (sb.Length == 0 || (sb.Length == 1 && hasSign))
                {
                    sb.Append('0');
                }
                sb.Append('.');
                hasDot = true;
            }
        }

        string result = sb.ToString();
        if (string.IsNullOrEmpty(result) || result == "-")
        {
            return result;
        }

        bool negative = result.StartsWith('-');
        string unsigned = negative ? result[1..] : result;

        int dotIndex = unsigned.IndexOf('.');
        string intPart = dotIndex >= 0 ? unsigned[..dotIndex] : unsigned;
        string fracPart = dotIndex >= 0 ? unsigned[dotIndex..] : string.Empty;

        // Strip leading zeros on integer part ("05" -> "5", "00" -> "0", "0.25" stays "0.25").
        if (intPart.Length > 1)
        {
            intPart = intPart.TrimStart('0');
            if (intPart.Length == 0)
            {
                intPart = "0";
            }
        }

        return negative ? "-" + intPart + fracPart : intPart + fracPart;
    }

    public static string? ValidateInteger(
        string? raw,
        string fieldName,
        int min,
        int max,
        bool required,
        out int value)
    {
        value = 0;
        string trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return required ? $"{fieldName} is required." : null;
        }

        if (!int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            return $"Enter a valid whole number for {fieldName}.";
        }

        if (value < min || value > max)
        {
            return $"{fieldName} must be between {min} and {max}.";
        }

        return null;
    }

    public static string? ValidateDecimal(
        string? raw,
        string fieldName,
        decimal min,
        decimal max,
        int maxDecimals,
        bool required,
        out decimal value)
    {
        value = 0m;
        string trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return required ? $"{fieldName} is required." : null;
        }

        if (!decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out value))
        {
            return $"Enter a valid number for {fieldName}.";
        }

        if (HasTooManyDecimals(trimmed, maxDecimals))
        {
            return maxDecimals == 0
                ? $"{fieldName} must be a whole number."
                : $"{fieldName} can have at most {maxDecimals} decimal places.";
        }

        if (value < min || value > max)
        {
            return $"{fieldName} must be between {min.ToString("0.##", CultureInfo.InvariantCulture)} and {max.ToString("0.##", CultureInfo.InvariantCulture)}.";
        }

        return null;
    }

    public static string? ValidateMoney(
        string? raw,
        string fieldName,
        decimal min,
        decimal max,
        bool required,
        out decimal value) =>
        ValidateDecimal(raw, fieldName, min, max, maxDecimals: 2, required, out value);

    public static string? ValidatePercentage(
        string? raw,
        string fieldName,
        bool required,
        out decimal value) =>
        ValidateDecimal(raw, fieldName, min: 0m, max: 100m, maxDecimals: 2, required, out value);

    public static string? ValidateTime24h(
        string? raw,
        string fieldName,
        bool required,
        out TimeSpan value)
    {
        value = TimeSpan.Zero;
        string trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return required ? $"{fieldName} is required." : null;
        }

        if (!DateTime.TryParseExact(trimmed, Strict24hFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
        {
            return $"{fieldName} must use 24-hour HH:mm format (e.g. 08:00).";
        }

        value = dt.TimeOfDay;
        return null;
    }

    public static string? ValidateOptionalTime(
        string? raw,
        string fieldName,
        out TimeSpan? value)
    {
        value = null;
        string trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed == "-")
        {
            return null;
        }

        if (!DateTime.TryParseExact(trimmed, OptionalTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
        {
            return $"{fieldName} must use HH:mm format (e.g. 08:00) or be left blank.";
        }

        value = dt.TimeOfDay;
        return null;
    }

    public static string? ValidateText(
        string? raw,
        string fieldName,
        bool required,
        int minLength,
        int maxLength,
        bool allowControlChars = false)
    {
        string value = raw ?? string.Empty;
        if (!allowControlChars && value.Any(char.IsControl))
        {
            return $"{fieldName} contains invalid characters.";
        }

        string trimmed = value.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return required ? $"{fieldName} is required." : null;
        }

        if (trimmed.Length < minLength)
        {
            return $"{fieldName} must be at least {minLength} characters.";
        }

        if (trimmed.Length > maxLength)
        {
            return $"{fieldName} must not exceed {maxLength} characters.";
        }

        return null;
    }

    public static string? ValidateEmail(string? raw, bool required = true)
    {
        string trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return required ? "Email Address is required." : null;
        }

        return AuthInputValidator.ValidateEmail(trimmed);
    }

    public static string? ValidatePhone(string? raw, string fieldName = "Contact Number", bool required = false, int maxLength = 25)
    {
        string trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return required ? $"{fieldName} is required." : null;
        }

        if (trimmed.Length > maxLength)
        {
            return $"{fieldName} must not exceed {maxLength} characters.";
        }

        if (!PhoneRegex().IsMatch(trimmed))
        {
            return $"{fieldName} may only contain digits, spaces, +, -, and parentheses.";
        }

        return null;
    }

    public static string? ValidateEmployeeCode(string? raw, string fieldName = "Employee Code", bool required = false, int maxLength = 50)
    {
        string trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return required ? $"{fieldName} is required." : null;
        }

        if (trimmed.Length > maxLength)
        {
            return $"{fieldName} must not exceed {maxLength} characters.";
        }

        if (!EmployeeCodeRegex().IsMatch(trimmed))
        {
            return $"{fieldName} may only contain letters, numbers, hyphens, and underscores.";
        }

        return null;
    }

    private static bool HasTooManyDecimals(string numericText, int maxDecimals)
    {
        int dotIndex = numericText.IndexOf('.');
        if (dotIndex < 0)
        {
            return false;
        }

        int decimals = numericText.Length - dotIndex - 1;
        return decimals > maxDecimals;
    }

    [GeneratedRegex(@"^[0-9+\-\s()]+$")]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_-]+$")]
    private static partial Regex EmployeeCodeRegex();
}
