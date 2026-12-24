using MCT.PayrollAttendance.Data;

namespace MCT.PayrollAttendance.Configuration;

/// <summary>
/// Configuration for Supabase Auth (GoTrue) and the manage-auth-user Edge Function.
/// </summary>
public sealed class SupabaseAuthOptions
{
    public const int DefaultTimeoutMs = 15000;

    public string SupabaseUrl { get; init; } = string.Empty;
    public string PublishableKey { get; init; } = string.Empty;
    public string AdminFunctionUrl { get; init; } = string.Empty;
    public string RelaySecret { get; init; } = string.Empty;
    public int TimeoutMs { get; init; } = DefaultTimeoutMs;

    public bool IsSignInConfigured => ValidateSignIn().Count == 0;
    public bool IsAdminConfigured => ValidateAdmin().Count == 0;

    public IReadOnlyList<string> ValidateSignIn()
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(SupabaseUrl)
            || !Uri.TryCreate(SupabaseUrl.Trim(), UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            errors.Add("SUPABASE_URL (or SUPABASE_FUNCTION_URL) must be a valid HTTP/HTTPS URL.");
        }

        if (string.IsNullOrWhiteSpace(PublishableKey))
        {
            errors.Add("SUPABASE_PUBLISHABLE_KEY (or SUPABASE_ANON_KEY) is required.");
        }

        if (TimeoutMs <= 0)
        {
            errors.Add("SUPABASE_AUTH_TIMEOUT_MS must be greater than zero.");
        }

        return errors;
    }

    public IReadOnlyList<string> ValidateAdmin()
    {
        var errors = new List<string>(ValidateSignIn());

        if (string.IsNullOrWhiteSpace(AdminFunctionUrl)
            || !Uri.TryCreate(AdminFunctionUrl.Trim(), UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            errors.Add("SUPABASE_AUTH_ADMIN_FUNCTION_URL (or SUPABASE_URL) must be a valid HTTP/HTTPS URL.");
        }

        return errors;
    }

    public static SupabaseAuthOptions FromEnvironment(bool loadDotEnv = true)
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

        string supabaseUrl = ReadEnv("SUPABASE_URL", string.Empty).TrimEnd('/');
        if (string.IsNullOrWhiteSpace(supabaseUrl))
        {
            string fnUrl = ReadEnv("SUPABASE_FUNCTION_URL", string.Empty);
            if (Uri.TryCreate(fnUrl, UriKind.Absolute, out Uri? parsed))
            {
                supabaseUrl = $"{parsed.Scheme}://{parsed.Authority}";
            }
        }

        string adminFunctionUrl = ReadEnv("SUPABASE_AUTH_ADMIN_FUNCTION_URL", string.Empty);
        if (string.IsNullOrWhiteSpace(adminFunctionUrl) && !string.IsNullOrWhiteSpace(supabaseUrl))
        {
            adminFunctionUrl = $"{supabaseUrl}/functions/v1/manage-auth-user";
        }

        string relaySecret = ReadEnv("AUTH_ADMIN_SECRET", string.Empty);
        if (string.IsNullOrWhiteSpace(relaySecret))
        {
            relaySecret = ReadEnv("EMAIL_RELAY_SECRET", string.Empty);
        }

        return new SupabaseAuthOptions
        {
            SupabaseUrl = supabaseUrl,
            PublishableKey = apiKey,
            AdminFunctionUrl = adminFunctionUrl,
            RelaySecret = relaySecret,
            TimeoutMs = ReadIntEnv("SUPABASE_AUTH_TIMEOUT_MS", DefaultTimeoutMs)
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
