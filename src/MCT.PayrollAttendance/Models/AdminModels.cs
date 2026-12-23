using System.Text.Json.Serialization;

namespace MCT.PayrollAttendance.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UserRole
{
    Admin,
    Supervisor
}

public static class PayrollModules
{
    public static readonly (string Key, string Label)[] All =
    [
        ("Dashboard", "Dashboard"),
        ("Employees", "Employee Management"),
        ("Attendance", "Attendance"),
        ("Payroll", "Payroll Processing"),
        ("Deductions", "Deductions"),
        ("Payslips", "Payslip Management"),
        ("PayrollConfig", "Payroll Configuration")
    ];

    public static readonly string[] AllKeys = All.Select(m => m.Key).ToArray();
}

public sealed record DepartmentRecord(
    string DepartmentId,
    string Name,
    string Description,
    DateTime CreatedAt,
    bool IsActive = true);

public sealed record UserAccountRecord(
    string AccountId,
    string FullName,
    string Email,
    string PasswordHash,
    UserRole Role,
    IReadOnlyList<string> Departments,
    IReadOnlyList<string> AllowedModules,
    bool IsActive,
    DateTime CreatedAt)
{
    [JsonIgnore]
    public string DepartmentDisplay => Role == UserRole.Admin
        ? "All Departments"
        : (Departments.Count == 0 ? "-" : string.Join(", ", Departments));
}
