using System.Text.Json;
using MCT.PayrollAttendance.Models;

namespace MCT.PayrollAttendance.Services;

/// <summary>
/// Locally-persisted store for Payroll Configuration:
/// salary computation rules, 15th &amp; End-of-Month periods, OT/late/undertime rates,
/// allowance templates, statutory contribution rates, and withholding tax settings.
/// </summary>
public sealed class PayrollConfigStore
{
    private sealed class State
    {
        public PayrollConfiguration Config { get; set; } = PayrollConfiguration.Default;
        public List<PayrollPeriodRecord> Periods { get; set; } = [];
        public List<AllowanceRuleRecord> Allowances { get; set; } = [];
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly Lazy<PayrollConfigStore> SharedInstance = new(() => new PayrollConfigStore(GetDefaultStoragePath()));

    public static PayrollConfigStore Shared => SharedInstance.Value;

    private readonly string _storagePath;
    private readonly object _gate = new();
    private PayrollConfiguration _config;
    private List<PayrollPeriodRecord> _periods;
    private List<AllowanceRuleRecord> _allowances;

    public event EventHandler? ConfigChanged;

    public PayrollConfigStore(string storagePath)
    {
        _storagePath = storagePath;
        (_config, _periods, _allowances) = LoadFromDiskOrSeed();
    }

    public static string GetDefaultStoragePath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "MCT.PayrollAttendance", "payroll-config.json");
    }

    public PayrollConfiguration Current
    {
        get { lock (_gate) { return _config; } }
    }

    public IReadOnlyList<PayrollPeriodRecord> GetPeriods()
    {
        lock (_gate)
        {
            return _periods.OrderByDescending(p => p.StartDate).ToList();
        }
    }

    public IReadOnlyList<AllowanceRuleRecord> GetAllowances()
    {
        lock (_gate)
        {
            return _allowances.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    public ShiftScheduleConfig GetShiftSchedule()
    {
        var cfg = Current;
        if (!TimeSpan.TryParse(cfg.ShiftStart, out var start)) start = new TimeSpan(8, 0, 0);
        if (!TimeSpan.TryParse(cfg.ShiftEnd, out var end)) end = new TimeSpan(17, 0, 0);
        var amEnd = new TimeSpan(12, 0, 0);
        var pmStart = new TimeSpan(13, 0, 0);
        return new ShiftScheduleConfig(start, amEnd, pmStart, end, cfg.GracePeriodMinutes);
    }

    public void UpdateConfiguration(PayrollConfiguration updated)
    {
        if (updated.WorkingDaysPerMonth <= 0 || updated.HoursPerDay <= 0 || updated.SemiMonthlyDivisor <= 0)
        {
            throw new ArgumentException("Working days, hours per day, and divisor must be positive.");
        }
        if (updated.OvertimeRateMultiplier < 1.0m || updated.LateDeductionMultiplier < 0m || updated.UndertimeDeductionMultiplier < 0m)
        {
            throw new ArgumentException("Invalid overtime, late, or undertime rate.");
        }
        if (updated.SssEmployeeRate < 0m || updated.PhilHealthEmployeeRate < 0m || updated.PagIbigMonthlyFixed < 0m || updated.WithholdingTaxRate < 0m)
        {
            throw new ArgumentException("Contribution and tax rates cannot be negative.");
        }

        lock (_gate)
        {
            _config = updated;
            SaveToDisk();
        }
        ConfigChanged?.Invoke(this, EventArgs.Empty);
    }

    public PayrollPeriodRecord CreatePeriod(DateTime startDate, DateTime endDate, DateTime payDate, string cutoffType)
    {
        if (endDate < startDate)
        {
            throw new ArgumentException("End date must be on or after start date.");
        }

        string label = $"{startDate:MMM d} – {endDate:MMM d, yyyy}";
        string code = $"{startDate:yyyy-MM}{(startDate.Day <= 15 ? "A" : "B")}";

        PayrollPeriodRecord created;
        lock (_gate)
        {
            if (_periods.Any(p => p.Label.Equals(label, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"Payroll period '{label}' already exists.");
            }

            created = new PayrollPeriodRecord(code, label, startDate.Date, endDate.Date, payDate.Date, cutoffType, "Open");
            _periods.Insert(0, created);
            SaveToDisk();
        }

        ConfigChanged?.Invoke(this, EventArgs.Empty);
        return created;
    }

    public void UpdatePeriodStatus(string periodId, string status)
    {
        lock (_gate)
        {
            int idx = _periods.FindIndex(p => p.PeriodId.Equals(periodId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                _periods[idx] = _periods[idx] with { Status = status };
                SaveToDisk();
            }
        }
        ConfigChanged?.Invoke(this, EventArgs.Empty);
    }

    public AllowanceRuleRecord AddAllowanceRule(string name, decimal defaultMonthlyAmount, bool isTaxable)
    {
        string trimmed = name.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new ArgumentException("Allowance name is required.", nameof(name));
        }
        if (defaultMonthlyAmount < 0m)
        {
            throw new ArgumentException("Allowance amount cannot be negative.", nameof(defaultMonthlyAmount));
        }

        AllowanceRuleRecord created;
        lock (_gate)
        {
            if (_allowances.Any(a => a.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"Allowance '{trimmed}' already exists.");
            }

            string id = $"ALW-{_allowances.Count + 1:000}";
            created = new AllowanceRuleRecord(id, trimmed, defaultMonthlyAmount, isTaxable, true);
            _allowances.Add(created);
            SaveToDisk();
        }

        ConfigChanged?.Invoke(this, EventArgs.Empty);
        return created;
    }

    public void ToggleAllowanceActive(string allowanceId)
    {
        lock (_gate)
        {
            int idx = _allowances.FindIndex(a => a.AllowanceId.Equals(allowanceId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                _allowances[idx] = _allowances[idx] with { IsActive = !_allowances[idx].IsActive };
                SaveToDisk();
            }
        }
        ConfigChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ResetToDefaults()
    {
        lock (_gate)
        {
            _config = PayrollConfiguration.Default;
            _periods = CreateDefaultPeriods();
            _allowances = CreateDefaultAllowances();
            SaveToDisk();
        }
        ConfigChanged?.Invoke(this, EventArgs.Empty);
    }

    private (PayrollConfiguration, List<PayrollPeriodRecord>, List<AllowanceRuleRecord>) LoadFromDiskOrSeed()
    {
        try
        {
            if (File.Exists(_storagePath))
            {
                var state = JsonSerializer.Deserialize<State>(File.ReadAllText(_storagePath), JsonOptions);
                if (state is not null && state.Periods.Count > 0)
                {
                    return (state.Config, state.Periods, state.Allowances);
                }
            }
        }
        catch
        {
            // Fall back to defaults
        }

        var config = PayrollConfiguration.Default;
        var periods = CreateDefaultPeriods();
        var allowances = CreateDefaultAllowances();
        SaveStateToDisk(config, periods, allowances);
        return (config, periods, allowances);
    }

    private static List<PayrollPeriodRecord> CreateDefaultPeriods() =>
    [
        new("2025-05A", "May 1 – May 15, 2025", new DateTime(2025, 5, 1), new DateTime(2025, 5, 15), new DateTime(2025, 5, 15), "15th", "Open"),
        new("2025-04B", "Apr 16 – Apr 30, 2025", new DateTime(2025, 4, 16), new DateTime(2025, 4, 30), new DateTime(2025, 4, 30), "End of Month", "Processed"),
        new("2025-04A", "Apr 1 – Apr 15, 2025", new DateTime(2025, 4, 1), new DateTime(2025, 4, 15), new DateTime(2025, 4, 15), "15th", "Closed"),
        new("2025-03B", "Mar 16 – Mar 31, 2025", new DateTime(2025, 3, 16), new DateTime(2025, 3, 31), new DateTime(2025, 3, 31), "End of Month", "Closed")
    ];

    private static List<AllowanceRuleRecord> CreateDefaultAllowances() =>
    [
        new("ALW-001", "Rice Subsidy", 2000m, false, true),
        new("ALW-002", "Transportation Allowance", 1500m, false, true),
        new("ALW-003", "Meal Allowance", 1000m, true, true),
        new("ALW-004", "Communication Allowance", 1000m, true, true)
    ];

    private void SaveToDisk() => SaveStateToDisk(_config, _periods, _allowances);

    private void SaveStateToDisk(PayrollConfiguration config, List<PayrollPeriodRecord> periods, List<AllowanceRuleRecord> allowances)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_storagePath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_storagePath, JsonSerializer.Serialize(new State
            {
                Config = config,
                Periods = periods,
                Allowances = allowances
            }, JsonOptions));
        }
        catch
        {
            // Ignore disk write errors in restricted environments
        }
    }
}
