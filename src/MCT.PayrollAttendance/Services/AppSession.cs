using MCT.PayrollAttendance.Data.Repositories;

namespace MCT.PayrollAttendance.Services;

/// <summary>
/// Holds the currently authenticated user session for the desktop application.
/// </summary>
public static class AppSession
{
    public static AuthenticatedUser? CurrentUser { get; private set; }

    public static void SetUser(AuthenticatedUser? user) => CurrentUser = user;

    public static void Clear() => CurrentUser = null;
}
