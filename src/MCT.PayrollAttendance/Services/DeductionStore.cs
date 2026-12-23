using System.Text.Json;
using MCT.PayrollAttendance.Models;

namespace MCT.PayrollAttendance.Services;

/// <summary>
/// Locally-persisted store for Employee Loans, Cash Advances, and Other Company Deductions.
/// </summary>
public sealed class DeductionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly Lazy<DeductionStore> SharedInstance = new(() => new DeductionStore(GetDefaultStoragePath()));

    public static DeductionStore Shared => SharedInstance.Value;

    private readonly string _storagePath;
    private readonly object _gate = new();
    private List<EmployeeDeductionItem> _items;

    public event EventHandler? DeductionsChanged;

    public DeductionStore(string storagePath)
    {
        _storagePath = storagePath;
        _items = LoadFromDiskOrSeed();
    }

    public static string GetDefaultStoragePath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "MCT.PayrollAttendance", "deductions.json");
    }

    public IReadOnlyList<EmployeeDeductionItem> GetAll()
    {
        lock (_gate)
        {
            return _items.OrderBy(i => i.EmployeeName, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    public IReadOnlyList<EmployeeDeductionItem> GetForEmployee(string employeeId)
    {
        lock (_gate)
        {
            return _items
                .Where(i => i.IsActive && i.EmployeeId.Equals(employeeId, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
    }

    public (decimal Loans, decimal CashAdvances, decimal OtherDeductions) GetTotalsForEmployee(string employeeId)
    {
        var list = GetForEmployee(employeeId);
        decimal loans = list.Where(i => i.Category == DeductionCategory.EmployeeLoan).Sum(i => i.AmountPerPeriod);
        decimal advances = list.Where(i => i.Category == DeductionCategory.CashAdvance).Sum(i => i.AmountPerPeriod);
        decimal other = list.Where(i => i.Category == DeductionCategory.OtherCompanyDeduction).Sum(i => i.AmountPerPeriod);
        return (loans, advances, other);
    }

    public EmployeeDeductionItem AddDeduction(
        EmployeeRecord employee,
        DeductionCategory category,
        string description,
        decimal amountPerPeriod,
        decimal totalBalance)
    {
        if (amountPerPeriod <= 0m)
        {
            throw new ArgumentException("Amount per period must be greater than zero.", nameof(amountPerPeriod));
        }

        EmployeeDeductionItem created;
        lock (_gate)
        {
            int nextNum = _items.Count + 1;
            string id = $"DED-{nextNum:000}";
            while (_items.Any(i => i.DeductionId.Equals(id, StringComparison.OrdinalIgnoreCase)))
            {
                nextNum++;
                id = $"DED-{nextNum:000}";
            }

            created = new EmployeeDeductionItem(
                id,
                employee.EmployeeId,
                employee.FullName,
                category,
                description.Trim(),
                amountPerPeriod,
                Math.Max(amountPerPeriod, totalBalance),
                true,
                DateTime.Now);

            _items.Add(created);
            SaveToDisk();
        }

        DeductionsChanged?.Invoke(this, EventArgs.Empty);
        return created;
    }

    public void RemoveDeduction(string deductionId)
    {
        lock (_gate)
        {
            _items.RemoveAll(i => i.DeductionId.Equals(deductionId, StringComparison.OrdinalIgnoreCase));
            SaveToDisk();
        }
        DeductionsChanged?.Invoke(this, EventArgs.Empty);
    }

    private List<EmployeeDeductionItem> LoadFromDiskOrSeed()
    {
        try
        {
            if (File.Exists(_storagePath))
            {
                var loaded = JsonSerializer.Deserialize<List<EmployeeDeductionItem>>(File.ReadAllText(_storagePath), JsonOptions);
                if (loaded is not null)
                {
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to seeded items
        }

        var seeded = CreateDefaultDeductions();
        SaveStateToDisk(seeded);
        return seeded;
    }

    private static List<EmployeeDeductionItem> CreateDefaultDeductions() =>
    [
        new("DED-001", "EMP-2026-004", "Angelo Reyes", DeductionCategory.EmployeeLoan, "SSS Salary Loan", 1000m, 12000m, true, new DateTime(2025, 4, 1)),
        new("DED-002", "EMP-2026-005", "Liza Cruz", DeductionCategory.EmployeeLoan, "Company Cooperative Loan", 1000m, 8000m, true, new DateTime(2025, 4, 1)),
        new("DED-003", "EMP-2026-001", "Bernadette Balagot", DeductionCategory.CashAdvance, "Emergency Cash Advance", 500m, 1500m, true, new DateTime(2025, 4, 15)),
        new("DED-004", "EMP-2026-002", "John Doe", DeductionCategory.OtherCompanyDeduction, "Uniform & ID Replacement", 250m, 500m, true, new DateTime(2025, 4, 20))
    ];

    private void SaveToDisk() => SaveStateToDisk(_items);

    private void SaveStateToDisk(List<EmployeeDeductionItem> items)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_storagePath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_storagePath, JsonSerializer.Serialize(items, JsonOptions));
        }
        catch
        {
            // Ignore disk write errors
        }
    }
}
