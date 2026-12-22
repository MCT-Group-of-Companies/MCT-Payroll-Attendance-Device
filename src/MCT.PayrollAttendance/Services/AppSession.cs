using MCT.PayrollAttendance.Data.Repositories;

namespace MCT.PayrollAttendance.Services;

/// <summary>
/// Holds the currently authenticated user and active opaque session token strictly in process memory.
/// </summary>
public static class AppSession
{
    public static AuthenticatedUser? CurrentUser { get; private set; }

    public static string? SessionToken { get; private set; }

    public static bool IsAuthenticated =>
        CurrentUser is not null && !string.IsNullOrWhiteSpace(SessionToken);

    public static void SetSession(AuthenticatedUser user, string sessionToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (string.IsNullOrWhiteSpace(sessionToken))
        {
            throw new ArgumentException("Session token must not be null or whitespace.", nameof(sessionToken));
        }

        CurrentUser = user;
        SessionToken = sessionToken;
    }

    public static void Clear()
    {
        CurrentUser = null;
        SessionToken = null;
    }
}
