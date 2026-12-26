using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MCT.PayrollAttendance.Configuration;

namespace MCT.PayrollAttendance.Services.Auth;

/// <summary>
/// HTTP client for Supabase Auth (GoTrue) sign-in/recovery and the manage-auth-user Edge Function.
/// </summary>
public sealed class SupabaseAuthClient : ISupabaseAuthClient
{
    private readonly Func<SupabaseAuthOptions> _optionsProvider;
    private readonly HttpClient? _httpClient;

    public SupabaseAuthClient(Func<SupabaseAuthOptions>? optionsProvider = null, HttpClient? httpClient = null)
    {
        _optionsProvider = optionsProvider ?? (() => SupabaseAuthOptions.FromEnvironment());
        _httpClient = httpClient;
    }

    public async Task<SupabaseSignInResult> SignInWithPasswordAsync(
        string email,
        string password,
        CancellationToken ct = default)
    {
        SupabaseAuthOptions options = _optionsProvider();
        IReadOnlyList<string> errors = options.ValidateSignIn();
        if (errors.Count > 0)
        {
            return SupabaseSignInResult.Unavailable(
                $"Supabase Auth is not configured: {string.Join(" ", errors)}");
        }

        string endpoint = $"{options.SupabaseUrl.TrimEnd('/')}/auth/v1/token?grant_type=password";
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(new SignInPayload(email.Trim().ToLowerInvariant(), password))
        };
        AddSupabaseKeyHeaders(request, options.PublishableKey);

        try
        {
            using HttpResponseMessage response = await SendAsync(request, options.TimeoutMs, ct);
            string body = await response.Content.ReadAsStringAsync(ct);

            if (response.IsSuccessStatusCode)
            {
                SignInResponse? parsed = JsonSerializer.Deserialize<SignInResponse>(body);
                if (parsed?.User?.Id is { } userId && userId != Guid.Empty && !string.IsNullOrWhiteSpace(parsed.AccessToken))
                {
                    return SupabaseSignInResult.Ok(userId, parsed.AccessToken, parsed.RefreshToken);
                }

                return SupabaseSignInResult.Unavailable("Supabase Auth returned an incomplete sign-in response.");
            }

            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.UnprocessableEntity)
            {
                return SupabaseSignInResult.InvalidCredentials(ExtractErrorMessage(body));
            }

            return SupabaseSignInResult.Unavailable(
                $"Supabase Auth service returned {(int)response.StatusCode}: {ExtractErrorMessage(body) ?? response.ReasonPhrase}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return SupabaseSignInResult.Unavailable($"Unable to reach Supabase Auth: {ex.Message}");
        }
    }

    public async Task<SupabaseSignInResult> RefreshSessionAsync(
        string refreshToken,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return SupabaseSignInResult.InvalidCredentials("Refresh token is missing.");
        }

        SupabaseAuthOptions options = _optionsProvider();
        IReadOnlyList<string> errors = options.ValidateSignIn();
        if (errors.Count > 0)
        {
            return SupabaseSignInResult.Unavailable(
                $"Supabase Auth is not configured: {string.Join(" ", errors)}");
        }

        string endpoint = $"{options.SupabaseUrl.TrimEnd('/')}/auth/v1/token?grant_type=refresh_token";
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(new RefreshTokenPayload(refreshToken.Trim()))
        };
        AddSupabaseKeyHeaders(request, options.PublishableKey);

        try
        {
            using HttpResponseMessage response = await SendAsync(request, options.TimeoutMs, ct);
            string body = await response.Content.ReadAsStringAsync(ct);

            if (response.IsSuccessStatusCode)
            {
                SignInResponse? parsed = JsonSerializer.Deserialize<SignInResponse>(body);
                if (parsed?.User?.Id is { } userId && userId != Guid.Empty && !string.IsNullOrWhiteSpace(parsed.AccessToken))
                {
                    return SupabaseSignInResult.Ok(userId, parsed.AccessToken, parsed.RefreshToken ?? refreshToken);
                }

                return SupabaseSignInResult.Unavailable("Supabase Auth returned an incomplete token refresh response.");
            }

            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return SupabaseSignInResult.InvalidCredentials(ExtractErrorMessage(body) ?? "Supabase session refresh failed.");
            }

            return SupabaseSignInResult.Unavailable(
                $"Supabase Auth service returned {(int)response.StatusCode}: {ExtractErrorMessage(body) ?? response.ReasonPhrase}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return SupabaseSignInResult.Unavailable($"Unable to reach Supabase Auth: {ex.Message}");
        }
    }

    public async Task<ServiceResult<bool>> SendPasswordRecoveryAsync(
        string email,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.ValidationError, "Email address is required.");
        }

        SupabaseAuthOptions options = _optionsProvider();
        IReadOnlyList<string> errors = options.ValidateSignIn();
        if (errors.Count > 0)
        {
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.ValidationError,
                $"Supabase Auth is not configured: {string.Join(" ", errors)}");
        }

        string endpoint = $"{options.SupabaseUrl.TrimEnd('/')}/auth/v1/recover";
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(new RecoverPayload(email.Trim().ToLowerInvariant()))
        };
        AddSupabaseKeyHeaders(request, options.PublishableKey);

        try
        {
            using HttpResponseMessage response = await SendAsync(request, options.TimeoutMs, ct);
            if (response.IsSuccessStatusCode)
            {
                return ServiceResult<bool>.Ok(true);
            }

            string body = await response.Content.ReadAsStringAsync(ct);
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.Conflict,
                ExtractErrorMessage(body) ?? $"Password recovery failed ({(int)response.StatusCode}).");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.Conflict, $"Unable to reach Supabase Auth: {ex.Message}");
        }
    }

    public async Task<ServiceResult<Guid>> CreateUserAsync(
        string adminAccessToken,
        string email,
        string password,
        string role,
        string fullName,
        bool isActive,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(adminAccessToken))
        {
            return ServiceResult<Guid>.Fail(
                ServiceErrorCode.SessionInvalidated,
                "Your Supabase Auth session has expired. Please sign in again.");
        }

        SupabaseAuthOptions options = _optionsProvider();
        IReadOnlyList<string> errors = options.ValidateAdmin();
        if (errors.Count > 0)
        {
            return ServiceResult<Guid>.Fail(
                ServiceErrorCode.ValidationError,
                $"Supabase Auth admin function is not configured: {string.Join(" ", errors)}");
        }

        var payload = new ManageUserRequest(
            Action: "create",
            AuthUserId: null,
            Email: email.Trim().ToLowerInvariant(),
            Password: password,
            Role: role,
            FullName: fullName,
            IsActive: isActive);

        using var request = BuildAdminFunctionRequest(options, adminAccessToken, payload);

        try
        {
            using HttpResponseMessage response = await SendAsync(request, options.TimeoutMs, ct);
            string body = await response.Content.ReadAsStringAsync(ct);

            if (response.IsSuccessStatusCode)
            {
                ManageUserResponse? parsed = JsonSerializer.Deserialize<ManageUserResponse>(body);
                if (parsed?.AuthUserId is { } id && id != Guid.Empty)
                {
                    return ServiceResult<Guid>.Ok(id);
                }

                return ServiceResult<Guid>.Fail(
                    ServiceErrorCode.Conflict,
                    "Supabase Auth admin function did not return an authUserId.");
            }

            return MapAdminError<Guid>(response.StatusCode, body);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return ServiceResult<Guid>.Fail(ServiceErrorCode.Conflict, $"Unable to reach Supabase Auth admin function: {ex.Message}");
        }
    }

    public async Task<ServiceResult<bool>> UpdateUserAsync(
        string adminAccessToken,
        Guid authUserId,
        string? email,
        string? password,
        string? role,
        string? fullName,
        bool? isActive,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(adminAccessToken))
        {
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.SessionInvalidated,
                "Your Supabase Auth session has expired. Please sign in again.");
        }

        SupabaseAuthOptions options = _optionsProvider();
        IReadOnlyList<string> errors = options.ValidateAdmin();
        if (errors.Count > 0)
        {
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.ValidationError,
                $"Supabase Auth admin function is not configured: {string.Join(" ", errors)}");
        }

        var payload = new ManageUserRequest(
            Action: "update",
            AuthUserId: authUserId,
            Email: string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant(),
            Password: string.IsNullOrEmpty(password) ? null : password,
            Role: role,
            FullName: fullName,
            IsActive: isActive);

        using var request = BuildAdminFunctionRequest(options, adminAccessToken, payload);

        try
        {
            using HttpResponseMessage response = await SendAsync(request, options.TimeoutMs, ct);
            string body = await response.Content.ReadAsStringAsync(ct);

            return response.IsSuccessStatusCode
                ? ServiceResult<bool>.Ok(true)
                : MapAdminError<bool>(response.StatusCode, body);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.Conflict, $"Unable to reach Supabase Auth admin function: {ex.Message}");
        }
    }

    public async Task<ServiceResult<bool>> DeleteUserAsync(
        string adminAccessToken,
        Guid authUserId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(adminAccessToken))
        {
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.SessionInvalidated,
                "Your Supabase Auth session has expired. Please sign in again.");
        }

        SupabaseAuthOptions options = _optionsProvider();
        IReadOnlyList<string> errors = options.ValidateAdmin();
        if (errors.Count > 0)
        {
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.ValidationError,
                $"Supabase Auth admin function is not configured: {string.Join(" ", errors)}");
        }

        var payload = new ManageUserRequest(
            Action: "delete",
            AuthUserId: authUserId,
            Email: null,
            Password: null,
            Role: null,
            FullName: null,
            IsActive: null);

        using var request = BuildAdminFunctionRequest(options, adminAccessToken, payload);

        try
        {
            using HttpResponseMessage response = await SendAsync(request, options.TimeoutMs, ct);
            string body = await response.Content.ReadAsStringAsync(ct);

            return response.IsSuccessStatusCode
                ? ServiceResult<bool>.Ok(true)
                : MapAdminError<bool>(response.StatusCode, body);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.Conflict, $"Unable to reach Supabase Auth admin function: {ex.Message}");
        }
    }

    public async Task<ServiceResult<bool>> UpdateOwnPasswordAsync(
        string userAccessToken,
        string newPassword,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userAccessToken))
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.ValidationError, "User access token is required.");
        }

        if (string.IsNullOrEmpty(newPassword))
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.ValidationError, "New password is required.");
        }

        SupabaseAuthOptions options = _optionsProvider();
        IReadOnlyList<string> errors = options.ValidateSignIn();
        if (errors.Count > 0)
        {
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.ValidationError,
                $"Supabase Auth is not configured: {string.Join(" ", errors)}");
        }

        string endpoint = $"{options.SupabaseUrl.TrimEnd('/')}/auth/v1/user";
        using var request = new HttpRequestMessage(HttpMethod.Put, endpoint)
        {
            Content = JsonContent.Create(new UpdateOwnPasswordPayload(newPassword))
        };
        request.Headers.Add("apikey", options.PublishableKey.Trim());
        request.Headers.Add("Authorization", $"Bearer {userAccessToken.Trim()}");

        try
        {
            using HttpResponseMessage response = await SendAsync(request, options.TimeoutMs, ct);
            if (response.IsSuccessStatusCode)
            {
                return ServiceResult<bool>.Ok(true);
            }

            string body = await response.Content.ReadAsStringAsync(ct);
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.Conflict,
                ExtractErrorMessage(body) ?? $"Password update failed ({(int)response.StatusCode}).");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.Conflict, $"Unable to reach Supabase Auth: {ex.Message}");
        }
    }

    private static HttpRequestMessage BuildAdminFunctionRequest(
        SupabaseAuthOptions options,
        string adminAccessToken,
        ManageUserRequest payload)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, options.AdminFunctionUrl.Trim())
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Add("apikey", options.PublishableKey.Trim());
        request.Headers.Add("Authorization", $"Bearer {adminAccessToken.Trim()}");
        if (!string.IsNullOrWhiteSpace(options.RelaySecret))
        {
            request.Headers.Add("x-relay-secret", options.RelaySecret.Trim());
        }
        return request;
    }

    private static void AddSupabaseKeyHeaders(HttpRequestMessage request, string publishableKey)
    {
        string key = publishableKey.Trim();
        request.Headers.Add("apikey", key);
        if (!key.StartsWith("sb_publishable_", StringComparison.OrdinalIgnoreCase))
        {
            request.Headers.Add("Authorization", $"Bearer {key}");
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, int timeoutMs, CancellationToken ct)
    {
        if (_httpClient is not null)
        {
            return await _httpClient.SendAsync(request, ct);
        }

        using var ownedClient = SupabaseHttpClientFactory.CreateClient(timeoutMs);
        return await ownedClient.SendAsync(request, ct);
    }

    private static ServiceResult<T> MapAdminError<T>(HttpStatusCode statusCode, string body)
    {
        string detail = ExtractErrorMessage(body) ?? $"HTTP {(int)statusCode}";
        return statusCode switch
        {
            HttpStatusCode.Unauthorized => ServiceResult<T>.Fail(ServiceErrorCode.SessionInvalidated, detail),
            HttpStatusCode.Forbidden => ServiceResult<T>.Fail(ServiceErrorCode.Forbidden, detail),
            HttpStatusCode.NotFound => ServiceResult<T>.Fail(ServiceErrorCode.NotFound, detail),
            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity =>
                ServiceResult<T>.Fail(ServiceErrorCode.ValidationError, detail),
            _ => ServiceResult<T>.Fail(ServiceErrorCode.Conflict, detail)
        };
    }

    private static string? ExtractErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        string? extracted = null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("detail", out JsonElement detail))
                {
                    extracted = ExtractDetailMessage(detail);
                }

                extracted ??= TryGetNonEmptyString(root, "error_description")
                    ?? TryGetNonEmptyString(root, "msg")
                    ?? TryGetNonEmptyString(root, "error")
                    ?? TryGetNonEmptyString(root, "message");
            }
        }
        catch (JsonException)
        {
            // Fall through to raw body
        }

        extracted ??= body.Trim();
        if (string.IsNullOrWhiteSpace(extracted))
        {
            return null;
        }

        const int maxErrorLength = 300;
        return extracted.Length > maxErrorLength ? extracted[..maxErrorLength] : extracted;
    }

    private static string? ExtractDetailMessage(JsonElement detail)
    {
        if (detail.ValueKind == JsonValueKind.String)
        {
            string? value = detail.GetString()?.Trim();
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        if (detail.ValueKind == JsonValueKind.Object)
        {
            return TryGetNonEmptyString(detail, "msg")
                ?? TryGetNonEmptyString(detail, "message")
                ?? TryGetNonEmptyString(detail, "error_description");
        }

        return null;
    }

    private static string? TryGetNonEmptyString(JsonElement obj, string propertyName)
    {
        if (obj.TryGetProperty(propertyName, out JsonElement prop) && prop.ValueKind == JsonValueKind.String)
        {
            string? value = prop.GetString()?.Trim();
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }

    private sealed record SignInPayload(
        [property: JsonPropertyName("email")] string Email,
        [property: JsonPropertyName("password")] string Password);

    private sealed record RefreshTokenPayload(
        [property: JsonPropertyName("refresh_token")] string RefreshToken);

    private sealed record RecoverPayload(
        [property: JsonPropertyName("email")] string Email);

    private sealed record UpdateOwnPasswordPayload(
        [property: JsonPropertyName("password")] string Password);

    private sealed record SignInResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("user")] SignInUser? User);

    private sealed record SignInUser(
        [property: JsonPropertyName("id")] Guid Id);

    private sealed record ManageUserRequest(
        [property: JsonPropertyName("action")] string Action,
        [property: JsonPropertyName("authUserId")] Guid? AuthUserId,
        [property: JsonPropertyName("email")] string? Email,
        [property: JsonPropertyName("password")] string? Password,
        [property: JsonPropertyName("role")] string? Role,
        [property: JsonPropertyName("fullName")] string? FullName,
        [property: JsonPropertyName("isActive")] bool? IsActive);

    private sealed record ManageUserResponse(
        [property: JsonPropertyName("ok")] bool Ok,
        [property: JsonPropertyName("authUserId")] Guid? AuthUserId);
}
