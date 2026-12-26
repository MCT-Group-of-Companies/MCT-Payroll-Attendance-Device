namespace MCT.PayrollAttendance.Services.Auth;

public sealed record SupabaseSignInResult(
    bool Succeeded,
    Guid? AuthUserId,
    string? AccessToken,
    string? ErrorMessage,
    bool IsServiceUnavailable = false,
    string? RefreshToken = null)
{
    public static SupabaseSignInResult Ok(Guid authUserId, string accessToken, string? refreshToken = null) =>
        new(true, authUserId, accessToken, null, false, refreshToken);

    public static SupabaseSignInResult InvalidCredentials(string? message = null) =>
        new(false, null, null, message ?? "Invalid email address or password.", false, null);

    public static SupabaseSignInResult Unavailable(string message) =>
        new(false, null, null, message, true, null);
}

public interface ISupabaseAuthClient
{
    Task<SupabaseSignInResult> SignInWithPasswordAsync(
        string email,
        string password,
        CancellationToken ct = default);

    Task<SupabaseSignInResult> RefreshSessionAsync(
        string refreshToken,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> SendPasswordRecoveryAsync(
        string email,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> UpdateOwnPasswordAsync(
        string userAccessToken,
        string newPassword,
        CancellationToken ct = default);

    Task<ServiceResult<Guid>> CreateUserAsync(
        string adminAccessToken,
        string email,
        string password,
        string role,
        string fullName,
        bool isActive,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> UpdateUserAsync(
        string adminAccessToken,
        Guid authUserId,
        string? email,
        string? password,
        string? role,
        string? fullName,
        bool? isActive,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> DeleteUserAsync(
        string adminAccessToken,
        Guid authUserId,
        CancellationToken ct = default);
}
