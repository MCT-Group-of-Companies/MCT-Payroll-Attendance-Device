using System.Text.RegularExpressions;

namespace MCT.PayrollAttendance.Forms.Validation;

public sealed record FormValidationResult(
    bool IsValid,
    string? EmailError,
    string? PasswordError);

/// <summary>
/// Independent frontend input validator for <see cref="LoginForm"/> providing fast inline UI feedback.
/// </summary>
public static partial class LoginFormValidator
{
    public const int MaxEmailLength = 100;
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;

    [GeneratedRegex(
        @"^[^@\s<>""',;:()\[\]\\]+@(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,}$",
        RegexOptions.CultureInvariant)]
    private static partial Regex StrictEmailRegex();

    public static FormValidationResult Validate(string? email, string? password)
    {
        string? emailError = ValidateEmail(email);
        string? passwordError = ValidatePassword(password);
        return new FormValidationResult(
            emailError is null && passwordError is null,
            emailError,
            passwordError);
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
}
