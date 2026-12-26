using MCT.PayrollAttendance.Data.Repositories;

namespace MCT.PayrollAttendance.Services.Auth;

public sealed class AuthSecurityOptions
{
    public int MaxFailedAttempts { get; init; } = 5;
    public TimeSpan LockoutDuration { get; init; } = TimeSpan.FromMinutes(15);
    public TimeSpan InactivityTimeout { get; init; } = TimeSpan.FromHours(2);
    public TimeSpan HeartbeatInterval { get; init; } = TimeSpan.FromMinutes(5);
    public TimeSpan InactivityPollInterval { get; init; } = TimeSpan.FromSeconds(30);
}

public sealed record LoginRequest(string? Email, string? Password);

public enum AuthFailureReason
{
    None = 0,
    ValidationFailed = 1,
    InvalidCredentials = 2,
    AccountLocked = 3,
    DatabaseUnavailable = 4,
    MustChangePassword = 5,
    TempPasswordExpired = 6
}

public sealed record AuthResult(
    bool Succeeded,
    AuthenticatedUser? User,
    string? SessionToken,
    AuthFailureReason FailureReason,
    string Message,
    IReadOnlyDictionary<string, string> FieldErrors,
    DateTimeOffset? LockedUntil = null,
    string? SupabaseAccessToken = null,
    string? SupabaseRefreshToken = null)
{
    private static readonly IReadOnlyDictionary<string, string> EmptyErrors =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public static AuthResult Success(
        AuthenticatedUser user,
        string sessionToken,
        string? supabaseAccessToken = null,
        string? supabaseRefreshToken = null) =>
        new(true, user, sessionToken, AuthFailureReason.None, string.Empty, EmptyErrors, null, supabaseAccessToken, supabaseRefreshToken);

    public static AuthResult ValidationFailed(IReadOnlyDictionary<string, string> fieldErrors, string? message = null) =>
        new(false, null, null, AuthFailureReason.ValidationFailed,
            message ?? "Please correct the highlighted fields.", fieldErrors);

    public static AuthResult InvalidCredentials(string message = "Invalid email address or password.") =>
        new(false, null, null, AuthFailureReason.InvalidCredentials, message, EmptyErrors);

    public static AuthResult AccountLocked(DateTimeOffset lockedUntil, string message) =>
        new(false, null, null, AuthFailureReason.AccountLocked, message, EmptyErrors, lockedUntil);

    public static AuthResult DatabaseUnavailable(string message) =>
        new(false, null, null, AuthFailureReason.DatabaseUnavailable, message, EmptyErrors);

    public static AuthResult MustChangePasswordRequired(
        AuthenticatedUser user,
        string supabaseAccessToken,
        string message = "You must change your temporary password before continuing.") =>
        new(false, user, null, AuthFailureReason.MustChangePassword, message, EmptyErrors, null, supabaseAccessToken);

    public static AuthResult TempPasswordExpired(
        string message = "Your temporary password has expired. Please ask your System Administrator to resend your credentials.") =>
        new(false, null, null, AuthFailureReason.TempPasswordExpired, message, EmptyErrors);
}

public enum SessionStatusReason
{
    Active = 0,
    Expired = 1,
    Revoked = 2,
    NotFound = 3
}

public sealed record SessionStatusResult(
    bool IsActive,
    DateTimeOffset? ExpiresAt,
    SessionStatusReason Reason)
{
    public static SessionStatusResult Active(DateTimeOffset expiresAt) =>
        new(true, expiresAt, SessionStatusReason.Active);

    public static SessionStatusResult Expired(DateTimeOffset? expiresAt = null) =>
        new(false, expiresAt, SessionStatusReason.Expired);

    public static SessionStatusResult Revoked() =>
        new(false, null, SessionStatusReason.Revoked);

    public static SessionStatusResult NotFound() =>
        new(false, null, SessionStatusReason.NotFound);
}
