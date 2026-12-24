using MCT.PayrollAttendance.Data.Repositories;

namespace MCT.PayrollAttendance.Models;

/// <summary>
/// Core employee domain model used across Employee Management, Employee Details Hub, and Profile Pages.
/// </summary>
public sealed record EmployeeRecord(
    string EmployeeId,
    string Initials,
    string FullName,
    string CompanyNames,
    string Shift,
    string Status,
    DateTime DateHired,
    string Email,
    decimal BasicSalary,
    decimal Allowances,
    bool[] WorkingDays,
    bool HasSss = false,
    bool HasPhilHealth = false,
    bool HasPagIbig = false,
    bool HasCashBond = false,
    bool HasOthers = false,
    decimal? SssAmount = null,
    decimal? PhilHealthAmount = null,
    decimal? PagIbigAmount = null,
    decimal? CashBondAmount = null,
    decimal? OthersAmount = null,
    bool HasWithholdingTax = false,
    decimal? WithholdingTaxAmount = null,
    IReadOnlyList<AssignedCompanyInfo>? AssignedCompanies = null,
    long? DbEmployeeId = null)
{
    public string Company => CompanyNames;

    public IReadOnlyList<long> CompanyIds =>
        AssignedCompanies?.Select(c => c.CompanyId).ToList() ?? [];
}

public sealed record EmployeeFilterCriteria(
    string Query = "",
    string Company = "All Companies",
    string Status = "All Statuses",
    string Shift = "All Shifts",
    DateTime? HiredFrom = null,
    DateTime? HiredTo = null,
    long? CompanyId = null);

public sealed record EmployeeSummaryStats(
    int TotalEmployees,
    int ActiveEmployees,
    int InactiveEmployees,
    int RecentlyHired);

public static class EmployeeDirectoryService
{
    private static List<EmployeeRecord>? _sharedEmployees;

    public static List<EmployeeRecord> SharedEmployees => _sharedEmployees ??= CreateDefaultEmployees();

    public static void ReplaceSharedEmployees(IEnumerable<EmployeeRecord> employees)
    {
        _sharedEmployees = employees.ToList();
    }

    public static List<EmployeeRecord> CreateDefaultEmployees() =>
    [
        new("EMP-2026-001", "BB", "Bernadette Balagot", "MCT Hotel", "Morning", "Active", new DateTime(2023, 3, 15), "balagotbernadette@gmail.com", 28000m, 4000m, [false, true, true, true, true, true, false]),
        new("EMP-2026-002", "JD", "John Doe", "MCT Hotel", "Morning", "Active", new DateTime(2023, 6, 1), "john.doe@mct.com", 24000m, 3000m, [false, true, true, true, true, true, false]),
        new("EMP-2026-003", "MS", "Maria Santos", "MCT Corp", "Morning", "Active", new DateTime(2024, 1, 10), "maria.santos@mct.com", 30000m, 4500m, [false, true, true, true, true, true, false]),
        new("EMP-2026-004", "AR", "Angelo Reyes", "MCT Tech", "Night", "Active", new DateTime(2022, 11, 20), "angelo.reyes@mct.com", 42000m, 6000m, [false, true, true, true, true, true, true]),
        new("EMP-2026-005", "LC", "Liza Cruz", "MCT Corp", "Morning", "Active", new DateTime(2024, 4, 8), "liza.cruz@mct.com", 34000m, 5000m, [false, true, true, true, true, false, false]),
        new("EMP-2026-006", "KT", "Kevin Tan", "MCT Logistics", "Night", "Active", new DateTime(2023, 9, 12), "kevin.tan@mct.com", 26500m, 3500m, [false, true, true, true, true, true, true]),
        new("EMP-2026-007", "RG", "Rafael Garcia", "MCT Hotel", "Morning", "Active", DateTime.Today.AddDays(-25), "rafael.garcia@mct.com", 19500m, 2000m, [false, true, true, true, true, true, false]),
        new("EMP-2026-008", "CM", "Camille Mendoza", "MCT Corp", "Morning", "Active", new DateTime(2023, 2, 14), "camille.mendoza@mct.com", 38000m, 5500m, [false, true, true, true, true, true, false]),
        new("EMP-2026-009", "DL", "Daniel Lim", "MCT Tech", "Night", "Active", DateTime.Today.AddDays(-40), "daniel.lim@mct.com", 45000m, 6000m, [false, true, true, true, true, true, false]),
        new("EMP-2026-010", "EV", "Elena Villanueva", "MCT Logistics", "Morning", "Inactive", new DateTime(2024, 8, 5), "elena.villanueva@mct.com", 23000m, 2500m, [true, true, true, true, true, false, false]),
        new("EMP-2026-011", "JR", "Jerome Ramos", "MCT Hotel", "Night", "Resigned", new DateTime(2021, 7, 19), "jerome.ramos@mct.com", 22500m, 2500m, [false, true, true, true, true, true, true]),
        new("EMP-2026-012", "NP", "Nicole Pascual", "MCT Corp", "Morning", "Active", DateTime.Today.AddDays(-14), "nicole.pascual@mct.com", 24000m, 3000m, [false, true, true, true, true, true, false]),
        new("EMP-2026-013", "MR", "Marco Rivera", "MCT Tech", "Night", "Terminated", new DateTime(2024, 5, 11), "marco.rivera@mct.com", 29000m, 3000m, [false, true, true, true, true, true, false]),
        new("EMP-2026-014", "AT", "Andrea Torres", "MCT Logistics", "Morning", "Active", DateTime.Today.AddDays(-62), "andrea.torres@mct.com", 27500m, 3500m, [false, true, true, true, true, true, false])
    ];

    public static IReadOnlyList<EmployeeRecord> Filter(IEnumerable<EmployeeRecord> source, EmployeeFilterCriteria criteria)
    {
        string q = criteria.Query.Trim();

        return source.Where(e =>
            (string.IsNullOrEmpty(q) ||
             e.FullName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             e.EmployeeId.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             e.Shift.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             e.Email.Contains(q, StringComparison.OrdinalIgnoreCase)) &&
            (!criteria.CompanyId.HasValue || e.CompanyIds.Contains(criteria.CompanyId.Value)) &&
            (criteria.CompanyId.HasValue || criteria.Company == "All Companies" ||
             (e.AssignedCompanies is { Count: > 0 }
                 ? e.AssignedCompanies.Any(c => c.CompanyName.Equals(criteria.Company, StringComparison.OrdinalIgnoreCase))
                 : e.CompanyNames.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                     .Any(name => name.Equals(criteria.Company, StringComparison.OrdinalIgnoreCase)))) &&
            (criteria.Status == "All Statuses" || e.Status.Equals(criteria.Status, StringComparison.OrdinalIgnoreCase)) &&
            (criteria.Shift == "All Shifts" || e.Shift.Equals(criteria.Shift, StringComparison.OrdinalIgnoreCase)) &&
            (!criteria.HiredFrom.HasValue || e.DateHired.Date >= criteria.HiredFrom.Value.Date) &&
            (!criteria.HiredTo.HasValue || e.DateHired.Date <= criteria.HiredTo.Value.Date))
            .ToList();
    }

    public static EmployeeSummaryStats ComputeSummary(IEnumerable<EmployeeRecord> employees, DateTime? referenceDate = null)
    {
        var list = employees.ToList();
        DateTime refDate = (referenceDate ?? DateTime.Today).Date;
        DateTime recentCutoff = refDate.AddDays(-90);

        int total = list.Count;
        int active = list.Count(e => e.Status.Equals("Active", StringComparison.OrdinalIgnoreCase));
        int inactive = list.Count(e => !e.Status.Equals("Active", StringComparison.OrdinalIgnoreCase));
        int recent = list.Count(e => e.DateHired.Date >= recentCutoff && e.DateHired.Date <= refDate);

        return new EmployeeSummaryStats(total, active, inactive, recent);
    }

    public static decimal GetSssContribution(EmployeeRecord employee) =>
        !employee.HasSss ? 0m : (employee.SssAmount ?? Math.Round(employee.BasicSalary * Services.PayrollConfigStore.Shared.Current.SssEmployeeRate, 2));

    public static decimal GetPhilHealthContribution(EmployeeRecord employee) =>
        !employee.HasPhilHealth ? 0m : (employee.PhilHealthAmount ?? Math.Round(employee.BasicSalary * Services.PayrollConfigStore.Shared.Current.PhilHealthEmployeeRate, 2));

    public static decimal GetPagIbigContribution(EmployeeRecord employee) =>
        !employee.HasPagIbig ? 0m : (employee.PagIbigAmount ?? Services.PayrollConfigStore.Shared.Current.PagIbigMonthlyFixed);

    public static decimal GetCashBondContribution(EmployeeRecord employee) =>
        !employee.HasCashBond ? 0m : (employee.CashBondAmount ?? 0m);

    public static decimal GetOthersContribution(EmployeeRecord employee) =>
        !employee.HasOthers ? 0m : (employee.OthersAmount ?? 0m);

    public static decimal GetWithholdingTaxContribution(EmployeeRecord employee) =>
        !employee.HasWithholdingTax ? 0m : (employee.WithholdingTaxAmount ?? 0m);

    public static string FormatWorkingDays(bool[]? workingDays)
    {
        if (workingDays is null || workingDays.Length != 7)
        {
            return "0111110";
        }

        Span<char> chars = stackalloc char[7];
        for (int i = 0; i < 7; i++)
        {
            chars[i] = workingDays[i] ? '1' : '0';
        }

        return new string(chars);
    }

    public static bool[] ParseWorkingDays(string? workingDays)
    {
        if (string.IsNullOrWhiteSpace(workingDays) || workingDays.Length != 7)
        {
            return [false, true, true, true, true, true, false];
        }

        var result = new bool[7];
        bool anySelected = false;
        for (int i = 0; i < 7; i++)
        {
            if (workingDays[i] == '1')
            {
                result[i] = true;
                anySelected = true;
            }
            else if (workingDays[i] != '0')
            {
                return [false, true, true, true, true, true, false];
            }
        }

        return anySelected ? result : [false, true, true, true, true, true, false];
    }

    public static string FormatShiftDisplay(string? shift) =>
        string.Equals(shift?.Trim(), "NIGHT", StringComparison.OrdinalIgnoreCase) ? "Night" : "Morning";

    public static string ComputeInitials(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return "EM";
        }

        string[] parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1)
        {
            return parts[0].Length >= 2 ? parts[0][..2].ToUpperInvariant() : parts[0].ToUpperInvariant();
        }

        return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
    }

    /// <summary>
    /// Loads employees from PostgreSQL when configured and reachable; otherwise falls back to the built-in seed list.
    /// </summary>
    public static async Task<List<EmployeeRecord>> LoadEmployeesAsync(CancellationToken ct = default)
    {
        try
        {
            if (await Data.DbContextFactory.CanConnectAsync(ct))
            {
                var repo = new Data.Repositories.EmployeeRepository();
                var dbEmployees = await repo.GetAllAsync(ct);
                if (dbEmployees.Count > 0)
                {
                    return dbEmployees.ToList();
                }
            }
        }
        catch
        {
            // Fall back to default seed data when the database is not yet configured.
        }

        return CreateDefaultEmployees();
    }
}
