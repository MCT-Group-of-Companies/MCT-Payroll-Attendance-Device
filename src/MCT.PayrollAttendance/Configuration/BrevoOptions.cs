using System.Net.Mail;
using MCT.PayrollAttendance.Data;

namespace MCT.PayrollAttendance.Configuration;

/// <summary>
/// Configuration for Brevo's Transactional Email HTTP API.
/// </summary>
public sealed class BrevoOptions
{
    public const string DefaultBaseUrl = "https://api.brevo.com/v3/";
    public const string DefaultFromName = "MCT Payroll & Attendance";
    public const int DefaultTimeoutMs = 15000;

    public string ApiKey { get; init; } = string.Empty;
    public string FromEmail { get; init; } = string.Empty;
    public string FromName { get; init; } = DefaultFromName;
    public string BaseUrl { get; init; } = DefaultBaseUrl;
    public int TimeoutMs { get; init; } = DefaultTimeoutMs;

    public bool IsConfigured => Validate().Count == 0;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(ApiKey))
        {
            errors.Add("BREVO_API_KEY is required.");
        }

        if (string.IsNullOrWhiteSpace(FromEmail) || !MailAddress.TryCreate(FromEmail.Trim(), out _))
        {
            errors.Add("BREVO_FROM_EMAIL must be a valid email address.");
        }

        if (string.IsNullOrWhiteSpace(BaseUrl) || !Uri.TryCreate(BaseUrl.Trim(), UriKind.Absolute, out _))
        {
            errors.Add("BREVO_BASE_URL must be a valid absolute URL.");
        }

        if (TimeoutMs <= 0)
        {
            errors.Add("BREVO_TIMEOUT_MS must be greater than zero.");
        }

        return errors;
    }

    public static BrevoOptions FromEnvironment(bool loadDotEnv = true)
    {
        if (loadDotEnv)
        {
            DbContextFactory.LoadDotEnvIfPresent();
        }

        return new BrevoOptions
        {
            ApiKey = ReadEnv("BREVO_API_KEY", string.Empty),
            FromEmail = ReadEnv("BREVO_FROM_EMAIL", string.Empty),
            FromName = ReadEnv("BREVO_FROM_NAME", DefaultFromName),
            BaseUrl = ReadEnv("BREVO_BASE_URL", DefaultBaseUrl),
            TimeoutMs = ReadIntEnv("BREVO_TIMEOUT_MS", DefaultTimeoutMs)
        };
    }

    private static string ReadEnv(string key, string fallback)
    {
        string? value = Environment.GetEnvironmentVariable(key);
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    private static int ReadIntEnv(string key, int fallback)
    {
        string? value = Environment.GetEnvironmentVariable(key);
        return int.TryParse(value?.Trim(), out int parsed) ? parsed : fallback;
    }
}
