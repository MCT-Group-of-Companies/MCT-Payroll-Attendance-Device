using MCT.PayrollAttendance.Data;

namespace MCT.PayrollAttendance.Configuration;

/// <summary>
/// Configuration for private Supabase Storage retention of uploaded attendance files.
/// Reuses SUPABASE_URL and SUPABASE_PUBLISHABLE_KEY (or SUPABASE_ANON_KEY).
/// </summary>
public sealed class SupabaseStorageOptions
{
    public const string DefaultBucket = "attendance-files";
    public const long DefaultMaxBytes = 10L * 1024 * 1024; // 10 MB raw limit
    public const int DefaultTimeoutMs = 30000;

    public string SupabaseUrl { get; init; } = string.Empty;
    public string PublishableKey { get; init; } = string.Empty;
    public string Bucket { get; init; } = DefaultBucket;
    public long MaxBytes { get; init; } = DefaultMaxBytes;
    public int TimeoutMs { get; init; } = DefaultTimeoutMs;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(SupabaseUrl)
            || !Uri.TryCreate(SupabaseUrl.Trim(), UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            errors.Add("SUPABASE_URL must be a valid HTTP/HTTPS URL.");
        }

        if (string.IsNullOrWhiteSpace(PublishableKey))
        {
            errors.Add("SUPABASE_PUBLISHABLE_KEY (or SUPABASE_ANON_KEY) is required.");
        }

        if (string.IsNullOrWhiteSpace(Bucket))
        {
            errors.Add("SUPABASE_STORAGE_BUCKET must not be empty.");
        }

        if (MaxBytes <= 0)
        {
            errors.Add("SUPABASE_STORAGE_MAX_BYTES must be greater than zero.");
        }

        return errors;
    }

    public static SupabaseStorageOptions FromEnvironment(bool loadDotEnv = true)
    {
        if (loadDotEnv)
        {
            DbContextFactory.LoadDotEnvIfPresent();
        }

        SupabaseAuthOptions auth = SupabaseAuthOptions.FromEnvironment(loadDotEnv: false);
        string bucket = Environment.GetEnvironmentVariable("SUPABASE_STORAGE_BUCKET")?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(bucket))
        {
            bucket = DefaultBucket;
        }

        long maxBytes = DefaultMaxBytes;
        string? rawMax = Environment.GetEnvironmentVariable("SUPABASE_STORAGE_MAX_BYTES")?.Trim();
        if (!string.IsNullOrWhiteSpace(rawMax) && long.TryParse(rawMax, out long parsedMax) && parsedMax > 0)
        {
            maxBytes = parsedMax;
        }

        return new SupabaseStorageOptions
        {
            SupabaseUrl = auth.SupabaseUrl,
            PublishableKey = auth.PublishableKey,
            Bucket = bucket,
            MaxBytes = maxBytes,
            TimeoutMs = DefaultTimeoutMs
        };
    }
}
