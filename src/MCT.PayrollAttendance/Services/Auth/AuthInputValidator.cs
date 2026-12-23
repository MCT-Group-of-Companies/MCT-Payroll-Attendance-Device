using System.Text.RegularExpressions;

namespace MCT.PayrollAttendance.Services.Auth;

public sealed record AuthValidationResult(
    bool IsValid,
    IReadOnlyDictionary<string, string> Errors);

/// <summary>
/// Independent backend input validator used by <see cref="AuthenticationService"/> before any database call.
/// </summary>
public static partial class AuthInputValidator
{
    public const string EmailField = "email";
    public const string PasswordField = "password";

    public const int MaxEmailLength = 100;
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;

    // Strict email format: requires domain dot, rejects display-name syntax and whitespace.
    [GeneratedRegex(
        @"^[^@\s<>""',;:()\[\]\\]+@(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,}$",
        RegexOptions.CultureInvariant)]
    private static partial Regex StrictEmailRegex();

    public static AuthValidationResult ValidateLogin(LoginRequest? request)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        string? emailError = ValidateEmail(request?.Email);
        if (emailError is not null)
        {
            errors[EmailField] = emailError;
        }

        string? passwordError = ValidatePassword(request?.Password);
        if (passwordError is not null)
        {
            errors[PasswordField] = passwordError;
        }

        return new AuthValidationResult(errors.Count == 0, errors);
    }

    public static string? ValidateEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return "Email Address is required.";
        }

        string trimmed = email.Trim();
        if (trimmed.Length > MaxEmailLength)
        {
            return $"Email Address must not exceed {MaxEmailLength} characters.";
        }

        if (!StrictEmailRegex().IsMatch(trimmed))
        {
            return "Enter a valid email address (e.g. name@company.com).";
        }

        return null;
    }

    public static string? ValidatePassword(string? password)
    {
        // Password is never trimmed.
        if (string.IsNullOrEmpty(password))
        {
            return "Password is required.";
        }

        if (password.Any(char.IsControl))
        {
            return "Password contains invalid control characters.";
        }

        if (password.Length < MinPasswordLength)
        {
            return $"Password must be at least {MinPasswordLength} characters.";
        }

        if (password.Length > MaxPasswordLength)
        {
            return $"Password must not exceed {MaxPasswordLength} characters.";
        }

        return null;
    }

    /// <summary>
    /// Validates a user-chosen password for first-login rotation or password setup.
    /// </summary>
    public static string? ValidateNewPassword(string? password, string? currentTempPassword = null)
    {
        string? baseError = ValidatePassword(password);
        if (baseError is not null)
        {
            return baseError;
        }

        bool hasLetter = password!.Any(char.IsLetter);
        bool hasDigit = password!.Any(char.IsDigit);
        bool hasSpecial = password!.Any(ch => !char.IsLetterOrDigit(ch));

        if (!hasLetter || !hasDigit || !hasSpecial)
        {
            return "Password must include at least one letter, one digit, and one special character.";
        }

        if (currentTempPassword is not null && string.Equals(password, currentTempPassword, StringComparison.Ordinal))
        {
            return "New password must be different from your temporary password.";
        }

        return null;
    }
}
