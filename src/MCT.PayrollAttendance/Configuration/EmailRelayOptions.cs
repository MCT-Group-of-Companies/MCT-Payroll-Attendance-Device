using MCT.PayrollAttendance.Data;

namespace MCT.PayrollAttendance.Configuration;

/// <summary>
/// Configuration for the Supabase Edge Function email relay (keeps Brevo API keys off the client).
/// </summary>
public sealed class EmailRelayOptions
{
    public const int DefaultTimeoutMs = 15000;

    public string FunctionUrl { get; init; } = string.Empty;
    public string AnonKey { get; init; } = string.Empty;
    public string RelaySecret { get; init; } = string.Empty;
    public int TimeoutMs { get; init; } = DefaultTimeoutMs;

    public bool IsConfigured => Validate().Count == 0;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(FunctionUrl)
            || !Uri.TryCreate(FunctionUrl.Trim(), UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            errors.Add("SUPABASE_FUNCTION_URL must be a valid HTTP/HTTPS URL.");
        }

        if (string.IsNullOrWhiteSpace(AnonKey))
        {
            errors.Add("SUPABASE_PUBLISHABLE_KEY (or SUPABASE_ANON_KEY) is required.");
        }

        if (TimeoutMs <= 0)
        {
            errors.Add("EMAIL_RELAY_TIMEOUT_MS must be greater than zero.");
        }

        return errors;
    }

    public static EmailRelayOptions FromEnvironment(bool loadDotEnv = true)
    {
        if (loadDotEnv)
        {
            DbContextFactory.LoadDotEnvIfPresent();
        }

        string apiKey = ReadEnv("SUPABASE_PUBLISHABLE_KEY", string.Empty);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            apiKey = ReadEnv("SUPABASE_ANON_KEY", string.Empty);
        }

        return new EmailRelayOptions
        {
            FunctionUrl = ReadEnv("SUPABASE_FUNCTION_URL", string.Empty),
            AnonKey = apiKey,
            RelaySecret = ReadEnv("EMAIL_RELAY_SECRET", string.Empty),
            TimeoutMs = ReadIntEnv("EMAIL_RELAY_TIMEOUT_MS", DefaultTimeoutMs)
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
