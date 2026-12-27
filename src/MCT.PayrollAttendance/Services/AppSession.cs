using MCT.PayrollAttendance.Data.Repositories;

namespace MCT.PayrollAttendance.Services;

/// <summary>
/// Holds the currently authenticated user, active opaque session token, and Supervisor company scope in memory.
/// </summary>
public static class AppSession
{
    private static readonly List<AssignedCompanyInfo> _assignedCompanies = new();

    public static event Action? ActiveCompanyChanged;

    public static AuthenticatedUser? CurrentUser { get; private set; }

    public static string? SessionToken { get; private set; }

    public static string? SupabaseAccessToken { get; private set; }

    public static string? SupabaseRefreshToken { get; private set; }

    public static long? ActiveCompanyId { get; private set; }

    public static IReadOnlyList<AssignedCompanyInfo> AssignedCompanies => _assignedCompanies;

    public static string? ActiveCompanyName =>
        ActiveCompanyId.HasValue
            ? _assignedCompanies.FirstOrDefault(c => c.CompanyId == ActiveCompanyId.Value)?.CompanyName
            : null;

    public static bool IsAuthenticated =>
        CurrentUser is not null && !string.IsNullOrWhiteSpace(SessionToken);

    public static bool IsAdmin => CurrentUser?.IsAdmin == true;

    public static bool IsSupervisor => CurrentUser?.IsSupervisor == true;

    public static void SetSession(
        AuthenticatedUser user,
        string sessionToken,
        string? supabaseAccessToken = null,
        string? supabaseRefreshToken = null)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (string.IsNullOrWhiteSpace(sessionToken))
        {
            throw new ArgumentException("Session token must not be null or whitespace.", nameof(sessionToken));
        }

        CurrentUser = user;
        SessionToken = sessionToken;
        SupabaseAccessToken = string.IsNullOrWhiteSpace(supabaseAccessToken) ? null : supabaseAccessToken;
        SupabaseRefreshToken = string.IsNullOrWhiteSpace(supabaseRefreshToken) ? null : supabaseRefreshToken;

        _assignedCompanies.Clear();
        if (user.IsSupervisor)
        {
            var ordered = (user.AssignedCompanies ?? [])
                .DistinctBy(c => c.CompanyId)
                .OrderBy(c => c.CompanyName, StringComparer.OrdinalIgnoreCase)
                .ToList();
            _assignedCompanies.AddRange(ordered);
            ActiveCompanyId = _assignedCompanies.Count > 0 ? _assignedCompanies[0].CompanyId : null;
        }
        else
        {
            ActiveCompanyId = null;
        }
    }

    public static bool SetActiveCompany(long companyId)
    {
        if (!IsSupervisor)
        {
            return false;
        }

        if (!_assignedCompanies.Any(c => c.CompanyId == companyId))
        {
            return false;
        }

        if (ActiveCompanyId == companyId)
        {
            return true;
        }

        ActiveCompanyId = companyId;
        ActiveCompanyChanged?.Invoke();
        return true;
    }

    public static void RefreshAssignedCompanies(
        IReadOnlyList<AssignedCompanyInfo> assignedCompanies,
        long? preferredCompanyId = null)
    {
        ArgumentNullException.ThrowIfNull(assignedCompanies);

        long? previousCompanyId = ActiveCompanyId;

        _assignedCompanies.Clear();
        _assignedCompanies.AddRange(
            assignedCompanies
                .DistinctBy(c => c.CompanyId)
                .OrderBy(c => c.CompanyName, StringComparer.OrdinalIgnoreCase));

        if (!IsSupervisor)
        {
            ActiveCompanyId = null;
            return;
        }

        if (preferredCompanyId.HasValue && _assignedCompanies.Any(c => c.CompanyId == preferredCompanyId.Value))
        {
            ActiveCompanyId = preferredCompanyId.Value;
        }
        else if (previousCompanyId.HasValue && _assignedCompanies.Any(c => c.CompanyId == previousCompanyId.Value))
        {
            ActiveCompanyId = previousCompanyId.Value;
        }
        else
        {
            ActiveCompanyId = _assignedCompanies.Count > 0 ? _assignedCompanies[0].CompanyId : null;
        }

        if (CurrentUser is not null)
        {
            CurrentUser = CurrentUser with
            {
                AssignedCompanyIds = _assignedCompanies.Select(c => c.CompanyId).ToList(),
                AssignedCompanies = _assignedCompanies.ToList()
            };
        }

        if (previousCompanyId != ActiveCompanyId)
        {
            ActiveCompanyChanged?.Invoke();
        }
    }

    public static void UpdateSupabaseTokens(string? accessToken, string? refreshToken = null)
    {
        SupabaseAccessToken = string.IsNullOrWhiteSpace(accessToken) ? null : accessToken.Trim();
        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            SupabaseRefreshToken = refreshToken.Trim();
        }
    }

    public static void Clear()
    {
        CurrentUser = null;
        SessionToken = null;
        SupabaseAccessToken = null;
        SupabaseRefreshToken = null;
        ActiveCompanyId = null;
        _assignedCompanies.Clear();
    }
}
