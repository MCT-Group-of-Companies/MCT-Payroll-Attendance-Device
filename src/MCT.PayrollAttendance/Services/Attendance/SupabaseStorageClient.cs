using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Services.Attendance;

public sealed record StorageUploadOutcome(
    string Bucket,
    string StoragePath,
    string Compression,
    string ContentType,
    long OriginalSizeBytes,
    long StoredSizeBytes);

public interface ISupabaseStorageClient
{
    long MaxAllowedBytes { get; }

    Task<ServiceResult<StorageUploadOutcome>> UploadAdaptiveAsync(
        long companyId,
        string fileName,
        ReadOnlyMemory<byte> rawBytes,
        CancellationToken ct = default);

    Task<ServiceResult<byte[]>> DownloadAndDecompressAsync(
        string bucket,
        string storagePath,
        string compression,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> DeleteObjectAsync(
        string bucket,
        string storagePath,
        CancellationToken ct = default);
}

/// <summary>
/// Supabase Storage REST client for private attendance file retention with adaptive GZip compression,
/// immutable UUID object keys, and automatic single-retry JWT refresh on 401.
/// </summary>
public sealed class SupabaseStorageClient : ISupabaseStorageClient
{
    private readonly Func<SupabaseStorageOptions> _optionsProvider;
    private readonly ISupabaseAuthClient _authClient;
    private readonly Func<string?> _accessTokenProvider;
    private readonly Func<string?> _refreshTokenProvider;
    private readonly Action<string?, string?> _onTokensRefreshed;
    private readonly HttpClient? _httpClient;

    public SupabaseStorageClient(
        Func<SupabaseStorageOptions>? optionsProvider = null,
        ISupabaseAuthClient? authClient = null,
        Func<string?>? accessTokenProvider = null,
        Func<string?>? refreshTokenProvider = null,
        Action<string?, string?>? onTokensRefreshed = null,
        HttpClient? httpClient = null)
    {
        _optionsProvider = optionsProvider ?? (() => SupabaseStorageOptions.FromEnvironment());
        _authClient = authClient ?? new SupabaseAuthClient();
        _accessTokenProvider = accessTokenProvider ?? (() => AppSession.SupabaseAccessToken);
        _refreshTokenProvider = refreshTokenProvider ?? (() => AppSession.SupabaseRefreshToken);
        _onTokensRefreshed = onTokensRefreshed ?? ((access, refresh) => AppSession.UpdateSupabaseTokens(access, refresh));
        _httpClient = httpClient;
    }

    public long MaxAllowedBytes => _optionsProvider().MaxBytes;

    public async Task<ServiceResult<StorageUploadOutcome>> UploadAdaptiveAsync(
        long companyId,
        string fileName,
        ReadOnlyMemory<byte> rawBytes,
        CancellationToken ct = default)
    {
        SupabaseStorageOptions options = _optionsProvider();
        IReadOnlyList<string> configErrors = options.Validate();
        if (configErrors.Count > 0)
        {
            return ServiceResult<StorageUploadOutcome>.Fail(
                ServiceErrorCode.StorageUploadFailed,
                $"Supabase Storage is not configured: {string.Join(" ", configErrors)}");
        }

        if (rawBytes.Length == 0)
        {
            return ServiceResult<StorageUploadOutcome>.Fail(
                ServiceErrorCode.ValidationError,
                "The selected attendance file is empty.");
        }

        if (rawBytes.Length > options.MaxBytes)
        {
            return ServiceResult<StorageUploadOutcome>.Fail(
                ServiceErrorCode.ValidationError,
                $"The file exceeds the maximum allowed size of {options.MaxBytes / (1024 * 1024)} MB.");
        }

        string originalMime = ResolveOriginalContentType(fileName);
        byte[] compressed = CompressGzip(rawBytes.Span);
        bool useGzip = compressed.Length < rawBytes.Length;

        byte[] payloadBytes = useGzip ? compressed : rawBytes.ToArray();
        string compression = useGzip ? "GZIP" : "NONE";
        string objectContentType = useGzip ? "application/gzip" : "application/octet-stream";

        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        string sanitizedBase = SanitizeFileNameBase(Path.GetFileNameWithoutExtension(fileName));
        string fileGuid = Guid.NewGuid().ToString("N");
        string storagePath = useGzip
            ? $"{companyId}/{fileGuid}_{sanitizedBase}.gz"
            : $"{companyId}/{fileGuid}_{sanitizedBase}{SanitizeExtension(ext)}";

        string endpoint = BuildObjectUrl(options.SupabaseUrl, options.Bucket, storagePath);

        return await ExecuteWithAuthRetryAsync(
            options,
            accessToken =>
            {
                var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
                {
                    Content = new ByteArrayContent(payloadBytes)
                };
                req.Content.Headers.ContentType = new MediaTypeHeaderValue(objectContentType);
                req.Headers.Add("apikey", options.PublishableKey.Trim());
                req.Headers.Add("Authorization", $"Bearer {accessToken}");
                req.Headers.Add("x-upsert", "false");
                return req;
            },
            async response =>
            {
                if (response.IsSuccessStatusCode)
                {
                    return ServiceResult<StorageUploadOutcome>.Ok(new StorageUploadOutcome(
                        Bucket: options.Bucket,
                        StoragePath: storagePath,
                        Compression: compression,
                        ContentType: originalMime,
                        OriginalSizeBytes: rawBytes.Length,
                        StoredSizeBytes: payloadBytes.Length));
                }

                string body = await response.Content.ReadAsStringAsync(ct);
                return ServiceResult<StorageUploadOutcome>.Fail(
                    ServiceErrorCode.StorageUploadFailed,
                    $"Could not upload attendance file to storage ({(int)response.StatusCode}): {ExtractStorageError(body) ?? response.ReasonPhrase}");
            },
            ServiceErrorCode.StorageUploadFailed,
            "Unable to upload attendance file to Supabase Storage",
            ct);
    }

    public async Task<ServiceResult<byte[]>> DownloadAndDecompressAsync(
        string bucket,
        string storagePath,
        string compression,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(bucket) || string.IsNullOrWhiteSpace(storagePath))
        {
            return ServiceResult<byte[]>.Fail(
                ServiceErrorCode.NotFound,
                "This attendance batch does not have a retained file in storage.");
        }

        SupabaseStorageOptions options = _optionsProvider();
        IReadOnlyList<string> configErrors = options.Validate();
        if (configErrors.Count > 0)
        {
            return ServiceResult<byte[]>.Fail(
                ServiceErrorCode.StorageDownloadFailed,
                $"Supabase Storage is not configured: {string.Join(" ", configErrors)}");
        }

        string endpoint = BuildObjectUrl(options.SupabaseUrl, bucket, storagePath);

        return await ExecuteWithAuthRetryAsync(
            options,
            accessToken =>
            {
                var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
                req.Headers.Add("apikey", options.PublishableKey.Trim());
                req.Headers.Add("Authorization", $"Bearer {accessToken}");
                return req;
            },
            async response =>
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return ServiceResult<byte[]>.Fail(
                        ServiceErrorCode.NotFound,
                        "The retained attendance file was not found in storage.");
                }

                if (!response.IsSuccessStatusCode)
                {
                    string body = await response.Content.ReadAsStringAsync(ct);
                    return ServiceResult<byte[]>.Fail(
                        ServiceErrorCode.StorageDownloadFailed,
                        $"Could not download attendance file ({(int)response.StatusCode}): {ExtractStorageError(body) ?? response.ReasonPhrase}");
                }

                byte[] storedBytes = await response.Content.ReadAsByteArrayAsync(ct);
                if (string.Equals(compression, "GZIP", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        return ServiceResult<byte[]>.Ok(DecompressGzip(storedBytes));
                    }
                    catch (InvalidDataException ex)
                    {
                        return ServiceResult<byte[]>.Fail(
                            ServiceErrorCode.StorageDownloadFailed,
                            $"Failed to decompress retained attendance file: {ex.Message}");
                    }
                }

                return ServiceResult<byte[]>.Ok(storedBytes);
            },
            ServiceErrorCode.StorageDownloadFailed,
            "Unable to download attendance file from Supabase Storage",
            ct);
    }

    public async Task<ServiceResult<bool>> DeleteObjectAsync(
        string bucket,
        string storagePath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(bucket) || string.IsNullOrWhiteSpace(storagePath))
        {
            return ServiceResult<bool>.Ok(true);
        }

        SupabaseStorageOptions options = _optionsProvider();
        IReadOnlyList<string> configErrors = options.Validate();
        if (configErrors.Count > 0)
        {
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.StorageUploadFailed,
                $"Supabase Storage is not configured: {string.Join(" ", configErrors)}");
        }

        string endpoint = BuildObjectUrl(options.SupabaseUrl, bucket, storagePath);

        return await ExecuteWithAuthRetryAsync(
            options,
            accessToken =>
            {
                var req = new HttpRequestMessage(HttpMethod.Delete, endpoint);
                req.Headers.Add("apikey", options.PublishableKey.Trim());
                req.Headers.Add("Authorization", $"Bearer {accessToken}");
                return req;
            },
            async response =>
            {
                if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NotFound)
                {
                    return ServiceResult<bool>.Ok(true);
                }

                string body = await response.Content.ReadAsStringAsync(ct);
                return ServiceResult<bool>.Fail(
                    ServiceErrorCode.StorageUploadFailed,
                    $"Could not delete storage object ({(int)response.StatusCode}): {ExtractStorageError(body) ?? response.ReasonPhrase}");
            },
            ServiceErrorCode.StorageUploadFailed,
            "Unable to delete attendance file from Supabase Storage",
            ct);
    }

    private async Task<ServiceResult<T>> ExecuteWithAuthRetryAsync<T>(
        SupabaseStorageOptions options,
        Func<string, HttpRequestMessage> requestFactory,
        Func<HttpResponseMessage, Task<ServiceResult<T>>> handleResponse,
        ServiceErrorCode transportErrorCode,
        string transportErrorPrefix,
        CancellationToken ct)
    {
        string? accessToken = _accessTokenProvider();
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            accessToken = await TryRefreshAccessTokenAsync(ct);
            if (string.IsNullOrWhiteSpace(accessToken))
            {
                return ServiceResult<T>.Fail(
                    ServiceErrorCode.StorageAuthExpired,
                    "Your Supabase Storage session has expired. Please sign in again.");
            }
        }

        try
        {
            using HttpRequestMessage firstRequest = requestFactory(accessToken.Trim());
            using HttpResponseMessage firstResponse = await SendAsync(firstRequest, options.TimeoutMs, ct);

            if (firstResponse.StatusCode == HttpStatusCode.Unauthorized)
            {
                string? refreshedToken = await TryRefreshAccessTokenAsync(ct);
                if (string.IsNullOrWhiteSpace(refreshedToken))
                {
                    return ServiceResult<T>.Fail(
                        ServiceErrorCode.StorageAuthExpired,
                        "Your Supabase Storage session has expired. Please sign in again.");
                }

                using HttpRequestMessage retryRequest = requestFactory(refreshedToken.Trim());
                using HttpResponseMessage retryResponse = await SendAsync(retryRequest, options.TimeoutMs, ct);
                if (retryResponse.StatusCode == HttpStatusCode.Unauthorized)
                {
                    return ServiceResult<T>.Fail(
                        ServiceErrorCode.StorageAuthExpired,
                        "Your Supabase Storage session could not be refreshed. Please sign in again.");
                }

                return await handleResponse(retryResponse);
            }

            return await handleResponse(firstResponse);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return ServiceResult<T>.Fail(transportErrorCode, $"{transportErrorPrefix}: {ex.Message}");
        }
    }

    private async Task<string?> TryRefreshAccessTokenAsync(CancellationToken ct)
    {
        string? refreshToken = _refreshTokenProvider();
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return null;
        }

        SupabaseSignInResult refreshed = await _authClient.RefreshSessionAsync(refreshToken, ct);
        if (!refreshed.Succeeded || string.IsNullOrWhiteSpace(refreshed.AccessToken))
        {
            return null;
        }

        _onTokensRefreshed(refreshed.AccessToken, refreshed.RefreshToken ?? refreshToken);
        return refreshed.AccessToken;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, int timeoutMs, CancellationToken ct)
    {
        if (_httpClient is not null)
        {
            return await _httpClient.SendAsync(request, ct);
        }

        using var client = SupabaseHttpClientFactory.CreateClient(timeoutMs);
        return await client.SendAsync(request, ct);
    }

    public static byte[] CompressGzip(ReadOnlySpan<byte> rawBytes)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(rawBytes);
        }
        return output.ToArray();
    }

    public static byte[] DecompressGzip(byte[] compressedBytes)
    {
        using var input = new MemoryStream(compressedBytes, writable: false);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return output.ToArray();
    }

    public static string SanitizeFileNameBase(string rawBaseName)
    {
        if (string.IsNullOrWhiteSpace(rawBaseName))
        {
            return "attendance";
        }

        var sb = new StringBuilder(Math.Min(rawBaseName.Length, 120));
        foreach (char c in rawBaseName.Trim())
        {
            if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '.')
            {
                sb.Append(c);
            }
            else if (c is ' ' or '-')
            {
                sb.Append('_');
            }
        }

        string cleaned = sb.ToString();
        while (cleaned.Contains("..", StringComparison.Ordinal))
        {
            cleaned = cleaned.Replace("..", ".", StringComparison.Ordinal);
        }

        cleaned = cleaned.Trim('.', '_');
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            cleaned = "attendance";
        }

        return cleaned.Length <= 120 ? cleaned : cleaned[..120];
    }

    private static string SanitizeExtension(string ext) => ext switch
    {
        ".xlsx" => ".xlsx",
        ".xls" => ".xls",
        ".csv" => ".csv",
        _ => ".bin"
    };

    public static string ResolveOriginalContentType(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ".xls" => "application/vnd.ms-excel",
            ".csv" => "text/csv",
            _ => "application/octet-stream"
        };

    private static string BuildObjectUrl(string supabaseUrl, string bucket, string storagePath)
    {
        string escapedPath = string.Join("/", storagePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.EscapeDataString));
        return $"{supabaseUrl.TrimEnd('/')}/storage/v1/object/{Uri.EscapeDataString(bucket.Trim())}/{escapedPath}";
    }

    private static string? ExtractStorageError(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (string prop in new[] { "message", "error", "error_description" })
                {
                    if (doc.RootElement.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.String)
                    {
                        string? value = el.GetString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(value))
                        {
                            return value;
                        }
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Fall back to trimmed raw body
        }

        string trimmed = body.Trim();
        return trimmed.Length > 250 ? trimmed[..250] : trimmed;
    }
}
