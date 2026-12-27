using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Tests;

internal sealed class FakeSupabaseAuthClient : ISupabaseAuthClient
{
    private sealed class Entry
    {
        public Guid Id { get; init; }
        public string Email { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
    }

    private readonly Dictionary<Guid, Entry> _byId = new();

    public bool SimulateUnavailable { get; set; }

    public Guid Register(string email, string password, bool isActive = true)
    {
        Guid id = Guid.NewGuid();
        _byId[id] = new Entry
        {
            Id = id,
            Email = email.Trim().ToLowerInvariant(),
            Password = password,
            IsActive = isActive
        };
        return id;
    }

    public Task<SupabaseSignInResult> SignInWithPasswordAsync(
        string email,
        string password,
        CancellationToken ct = default)
    {
        if (SimulateUnavailable)
        {
            return Task.FromResult(SupabaseSignInResult.Unavailable("Supabase Auth unavailable."));
        }

        string normalized = email.Trim().ToLowerInvariant();
        Entry? entry = _byId.Values.FirstOrDefault(e => e.Email == normalized);
        if (entry is null || !entry.IsActive || entry.Password != password)
        {
            return Task.FromResult(SupabaseSignInResult.InvalidCredentials());
        }

        return Task.FromResult(SupabaseSignInResult.Ok(entry.Id, $"fake-jwt-{entry.Id:N}", $"fake-refresh-{entry.Id:N}"));
    }

    public Task<SupabaseSignInResult> RefreshSessionAsync(
        string refreshToken,
        CancellationToken ct = default)
    {
        if (SimulateUnavailable)
        {
            return Task.FromResult(SupabaseSignInResult.Unavailable("Supabase Auth unavailable."));
        }

        if (string.IsNullOrWhiteSpace(refreshToken) || !refreshToken.StartsWith("fake-refresh-", StringComparison.Ordinal))
        {
            return Task.FromResult(SupabaseSignInResult.InvalidCredentials("Invalid refresh token."));
        }

        string hex = refreshToken["fake-refresh-".Length..];
        if (!Guid.TryParseExact(hex, "N", out Guid id) || !_byId.TryGetValue(id, out Entry? entry) || !entry.IsActive)
        {
            return Task.FromResult(SupabaseSignInResult.InvalidCredentials("Refresh token expired."));
        }

        return Task.FromResult(SupabaseSignInResult.Ok(entry.Id, $"fake-jwt-refreshed-{entry.Id:N}", refreshToken));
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
        if (string.IsNullOrWhiteSpace(userAccessToken) || !userAccessToken.StartsWith("fake-jwt-", StringComparison.Ordinal))
        {
            return Task.FromResult(ServiceResult<bool>.Fail(ServiceErrorCode.ValidationError, "Invalid access token."));
        }

        string hex = userAccessToken["fake-jwt-".Length..];
        if (!Guid.TryParseExact(hex, "N", out Guid id) || !_byId.TryGetValue(id, out Entry? entry))
        {
            return Task.FromResult(ServiceResult<bool>.Fail(ServiceErrorCode.NotFound, "Auth user not found."));
        }

        entry.Password = newPassword;
        return Task.FromResult(ServiceResult<bool>.Ok(true));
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
        if (_byId.Values.Any(e => e.Email == normalized))
        {
            return Task.FromResult(ServiceResult<Guid>.Fail(ServiceErrorCode.Conflict, "Email already registered in Supabase Auth."));
        }

        Guid id = Register(normalized, password, isActive);
        return Task.FromResult(ServiceResult<Guid>.Ok(id));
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

    public Task<ServiceResult<bool>> DeleteUserAsync(
        string adminAccessToken,
        Guid authUserId,
        CancellationToken ct = default)
    {
        _byId.Remove(authUserId);
        return Task.FromResult(ServiceResult<bool>.Ok(true));
    }
}
