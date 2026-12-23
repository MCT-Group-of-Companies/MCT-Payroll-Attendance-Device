namespace MCT.PayrollAttendance.Services.Auth;

public sealed record SupabaseSignInResult(
    bool Succeeded,
    Guid? AuthUserId,
    string? AccessToken,
    string? ErrorMessage,
    bool IsServiceUnavailable = false)
{
    public static SupabaseSignInResult Ok(Guid authUserId, string accessToken) =>
        new(true, authUserId, accessToken, null, false);

    public static SupabaseSignInResult InvalidCredentials(string? message = null) =>
        new(false, null, null, message ?? "Invalid email address or password.", false);

    public static SupabaseSignInResult Unavailable(string message) =>
        new(false, null, null, message, true);
}

public interface ISupabaseAuthClient
{
    Task<SupabaseSignInResult> SignInWithPasswordAsync(
        string email,
        string password,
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
