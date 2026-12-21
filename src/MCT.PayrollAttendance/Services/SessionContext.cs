using MCT.PayrollAttendance.Models;

namespace MCT.PayrollAttendance.Services;

/// <summary>
/// Holds the currently authenticated user session and provides department- and module-level access checks.
/// </summary>
public static class SessionContext
{
    public static UserAccountRecord? CurrentUser { get; private set; }

    public static bool IsAuthenticated => CurrentUser is not null;

    public static bool IsAdmin => CurrentUser?.Role == UserRole.Admin;

    public static bool IsSupervisor => CurrentUser?.Role == UserRole.Supervisor;

    public static IReadOnlyList<string> AssignedDepartments =>
        IsSupervisor ? (CurrentUser?.Departments ?? []) : [];

    public static string AssignedDepartmentsDisplay =>
        AssignedDepartments.Count == 0 ? string.Empty : string.Join(", ", AssignedDepartments);

    public static void SetCurrentUser(UserAccountRecord? user)
    {
        CurrentUser = user;
    }

    public static void Clear()
    {
        CurrentUser = null;
    }

    public static bool CanAccessModule(string pageKey)
    {
        if (string.Equals(pageKey, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            return IsAdmin;
        }

        if (CurrentUser is null || IsAdmin)
        {
            return true;
        }

        if (CurrentUser.AllowedModules is null || CurrentUser.AllowedModules.Count == 0)
        {
            return false;
        }

        return CurrentUser.AllowedModules.Any(m =>
            m.Equals(pageKey, StringComparison.OrdinalIgnoreCase));
    }

    public static string GetDefaultAllowedModule()
    {
        if (CurrentUser is null || IsAdmin)
        {
            return "Dashboard";
        }

        foreach (var (key, _) in PayrollModules.All)
        {
            if (CanAccessModule(key))
            {
                return key;
            }
        }

        return "Dashboard";
    }

    public static bool CanAccessDepartment(string? department)
    {
        if (CurrentUser is null || IsAdmin)
        {
            return true;
        }

        if (AssignedDepartments.Count == 0 || string.IsNullOrWhiteSpace(department))
        {
            return false;
        }

        string target = department.Trim();
        return AssignedDepartments.Any(d => d.Equals(target, StringComparison.OrdinalIgnoreCase));
    }

    public static bool CanAccessEmployee(EmployeeRecord employee) =>
        CanAccessDepartment(employee.Department);

    public static IReadOnlyList<EmployeeRecord> FilterEmployeesForCurrentUser(IEnumerable<EmployeeRecord> employees)
    {
        if (CurrentUser is null || IsAdmin)
        {
            return employees.ToList();
        }

        return employees.Where(CanAccessEmployee).ToList();
    }

    public static IReadOnlyList<AttendanceRecord> FilterAttendanceForCurrentUser(
        IEnumerable<AttendanceRecord> records,
        IEnumerable<EmployeeRecord> employees)
    {
        if (CurrentUser is null || IsAdmin)
        {
            return records.ToList();
        }

        var allowedEmployees = FilterEmployeesForCurrentUser(employees).ToList();
        var allowedIds = allowedEmployees
            .Select(e => e.EmployeeId.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var allowedNames = allowedEmployees
            .Select(e => e.FullName.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return records
            .Where(r =>
                (!string.IsNullOrWhiteSpace(r.EmployeeId) && allowedIds.Contains(r.EmployeeId.Trim())) ||
                (!string.IsNullOrWhiteSpace(r.EmployeeName) && allowedNames.Contains(r.EmployeeName.Trim())))
            .ToList();
    }
}
