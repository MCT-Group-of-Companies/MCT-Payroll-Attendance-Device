using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Data.LocalMock;

/// <summary>
/// In-memory stand-in for Supabase Auth used exclusively in local mock mode so no external network calls occur.
/// </summary>
public sealed class LocalMockAuthClient : ISupabaseAuthClient
{
    private const string JwtPrefix = "local-mock-jwt-";
    private const string RefreshPrefix = "local-mock-refresh-";

    private sealed class Entry
    {
        public Guid Id { get; init; }
        public string Email { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
    }

    private readonly object _lock = new();
    private readonly Dictionary<Guid, Entry> _byId = new();

    public Guid Register(string email, string password, bool isActive = true)
    {
        string normalized = email.Trim().ToLowerInvariant();
        lock (_lock)
        {
            Entry? existing = _byId.Values.FirstOrDefault(e => e.Email == normalized);
            if (existing is not null)
            {
                existing.Password = password;
                existing.IsActive = isActive;
                return existing.Id;
            }

            Guid id = Guid.NewGuid();
            _byId[id] = new Entry
            {
                Id = id,
                Email = normalized,
                Password = password,
                IsActive = isActive
            };
            return id;
        }
    }

    public Task<SupabaseSignInResult> SignInWithPasswordAsync(
        string email,
        string password,
        CancellationToken ct = default)
    {
        string normalized = (email ?? string.Empty).Trim().ToLowerInvariant();
        lock (_lock)
        {
            Entry? entry = _byId.Values.FirstOrDefault(e => e.Email == normalized);
            if (entry is null || !entry.IsActive || entry.Password != password)
            {
                return Task.FromResult(SupabaseSignInResult.InvalidCredentials());
            }

            return Task.FromResult(SupabaseSignInResult.Ok(
                entry.Id,
                $"{JwtPrefix}{entry.Id:N}",
                $"{RefreshPrefix}{entry.Id:N}"));
        }
    }

    public Task<SupabaseSignInResult> RefreshSessionAsync(
        string refreshToken,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken) || !refreshToken.StartsWith(RefreshPrefix, StringComparison.Ordinal))
        {
            return Task.FromResult(SupabaseSignInResult.InvalidCredentials("Invalid local mock refresh token."));
        }

        string hex = refreshToken[RefreshPrefix.Length..];
        lock (_lock)
        {
            if (!Guid.TryParseExact(hex, "N", out Guid id) || !_byId.TryGetValue(id, out Entry? entry) || !entry.IsActive)
            {
                return Task.FromResult(SupabaseSignInResult.InvalidCredentials("Local mock refresh token expired."));
            }

            return Task.FromResult(SupabaseSignInResult.Ok(entry.Id, $"{JwtPrefix}{entry.Id:N}", refreshToken));
        }
    }

    public Task<ServiceResult<bool>> SendPasswordRecoveryAsync(
        string email,
        CancellationToken ct = default) =>
        Task.FromResult(ServiceResult<bool>.Ok(true));

    public Task<ServiceResult<bool>> UpdateOwnPasswordAsync(
        string userAccessToken,
        string newPassword,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userAccessToken) || !userAccessToken.StartsWith(JwtPrefix, StringComparison.Ordinal))
        {
            return Task.FromResult(ServiceResult<bool>.Fail(ServiceErrorCode.ValidationError, "Invalid local mock access token."));
        }

        string hex = userAccessToken[JwtPrefix.Length..];
        lock (_lock)
        {
            if (!Guid.TryParseExact(hex, "N", out Guid id) || !_byId.TryGetValue(id, out Entry? entry))
            {
                return Task.FromResult(ServiceResult<bool>.Fail(ServiceErrorCode.NotFound, "Auth user not found."));
            }

            entry.Password = newPassword;
            return Task.FromResult(ServiceResult<bool>.Ok(true));
        }
    }

    public Task<ServiceResult<Guid>> CreateUserAsync(
        string adminAccessToken,
        string email,
        string password,
        string role,
        string fullName,
        bool isActive,
        CancellationToken ct = default)
    {
        string normalized = email.Trim().ToLowerInvariant();
        lock (_lock)
        {
            if (_byId.Values.Any(e => e.Email == normalized))
            {
                return Task.FromResult(ServiceResult<Guid>.Fail(ServiceErrorCode.Conflict, "Email already registered in local mock auth."));
            }

            Guid id = Guid.NewGuid();
            _byId[id] = new Entry
            {
                Id = id,
                Email = normalized,
                Password = password,
                IsActive = isActive
            };
            return Task.FromResult(ServiceResult<Guid>.Ok(id));
        }
    }

    public Task<ServiceResult<bool>> UpdateUserAsync(
        string adminAccessToken,
        Guid authUserId,
        string? email,
        string? password,
        string? role,
        string? fullName,
        bool? isActive,
        CancellationToken ct = default)
    {
        lock (_lock)
        {
            if (!_byId.TryGetValue(authUserId, out Entry? entry))
            {
                return Task.FromResult(ServiceResult<bool>.Fail(ServiceErrorCode.NotFound, "Auth user not found."));
            }

            if (!string.IsNullOrWhiteSpace(email))
            {
                entry.Email = email.Trim().ToLowerInvariant();
            }

            if (!string.IsNullOrEmpty(password))
            {
                entry.Password = password;
            }

            if (isActive.HasValue)
            {
                entry.IsActive = isActive.Value;
            }

            return Task.FromResult(ServiceResult<bool>.Ok(true));
        }
    }

    public Task<ServiceResult<bool>> DeleteUserAsync(
        string adminAccessToken,
        Guid authUserId,
        CancellationToken ct = default)
    {
        lock (_lock)
        {
            _byId.Remove(authUserId);
            return Task.FromResult(ServiceResult<bool>.Ok(true));
        }
    }
}
