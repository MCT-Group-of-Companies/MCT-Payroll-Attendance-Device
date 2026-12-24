using System.Text.Json;
using MCT.PayrollAttendance.Models;

namespace MCT.PayrollAttendance.Services;

/// <summary>
/// Shared, locally-persisted store for attendance records imported from biometrics CSVs.
/// </summary>
public sealed class AttendanceStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static readonly Lazy<AttendanceStore> SharedInstance = new(() => new AttendanceStore(GetDefaultStoragePath()));

    public static AttendanceStore Shared => SharedInstance.Value;

    private readonly string _storagePath;
    private readonly object _gate = new();
    private List<AttendanceRecord> _records;

    public event EventHandler? AttendanceChanged;

    public AttendanceStore(string storagePath)
    {
        _storagePath = storagePath;
        _records = LoadFromDiskOrSeed();
    }

    public static string GetDefaultStoragePath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "MCT.PayrollAttendance", "attendance.json");
    }

    public IReadOnlyList<AttendanceRecord> GetAll()
    {
        lock (_gate)
        {
            return _records
                .OrderByDescending(r => r.Date)
                .ThenBy(r => r.EmployeeName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public IReadOnlyList<AttendanceRecord> GetForEmployee(string employeeId, string employeeName)
    {
        lock (_gate)
        {
            return _records
                .Where(r =>
                    (!string.IsNullOrWhiteSpace(employeeId) && r.EmployeeId.Equals(employeeId, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(employeeName) && r.EmployeeName.Equals(employeeName, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(r => r.Date)
                .ToList();
        }
    }

    public AttendanceSummaryStats ComputeEmployeeSummary(string employeeId, string employeeName)
    {
        var list = GetForEmployee(employeeId, employeeName);
        if (list.Count == 0)
        {
            return new AttendanceSummaryStats(0, 0, 0, 0, 0, 0, 0, 0, 0);
        }

        int absent = list.Count(r => r.Status.Equals("Absent", StringComparison.OrdinalIgnoreCase));
        int leave = list.Count(r => r.Status.Equals("On Leave", StringComparison.OrdinalIgnoreCase) || r.Status.Equals("Leave", StringComparison.OrdinalIgnoreCase));
        var presentRows = list.Where(r =>
            !r.Status.Equals("Absent", StringComparison.OrdinalIgnoreCase) &&
            !r.Status.Equals("On Leave", StringComparison.OrdinalIgnoreCase) &&
            !r.Status.Equals("Leave", StringComparison.OrdinalIgnoreCase)).ToList();

        int present = presentRows.Count;
        int late = presentRows.Count(r => r.Status.Equals("Late", StringComparison.OrdinalIgnoreCase));
        int early = presentRows.Count(r => r.Status.Equals("Early", StringComparison.OrdinalIgnoreCase));
        double avgHours = presentRows.Count > 0 ? presentRows.Average(r => r.WorkedHours) : 0;
        int avgOt = presentRows.Count > 0 ? (int)Math.Round(presentRows.Average(r => r.OvertimeMinutes)) : 0;
        int totalLate = presentRows.Sum(r => r.LateMinutes);
        int totalOt = presentRows.Sum(r => r.OvertimeMinutes);
        int totalUndertime = presentRows.Sum(r => r.UndertimeMinutes);

        return new AttendanceSummaryStats(present, late, early, absent, leave, Math.Round(avgHours, 2), avgOt, totalLate, totalOt, totalUndertime);
    }

    public void UpsertRecord(AttendanceRecord record)
    {
        lock (_gate)
        {
            string key = BuildKey(record);
            int idx = _records.FindIndex(r => BuildKey(r).Equals(key, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                _records[idx] = record;
            }
            else
            {
                _records.Add(record);
            }
            SaveToDisk(_records);
        }
        AttendanceChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ReplaceAll(IEnumerable<AttendanceRecord> records)
    {
        lock (_gate)
        {
            _records = records.ToList();
            SaveToDisk(_records);
        }
        AttendanceChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Merge(IEnumerable<AttendanceRecord> incoming)
    {
        lock (_gate)
        {
            var map = _records.ToDictionary(
                r => BuildKey(r),
                r => r,
                StringComparer.OrdinalIgnoreCase);

            foreach (var rec in incoming)
            {
                map[BuildKey(rec)] = rec;
            }

            _records = map.Values.ToList();
            SaveToDisk(_records);
        }
        AttendanceChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ResetToDefaults()
    {
        lock (_gate)
        {
            _records = CreateDefaultSeedRecords();
            SaveToDisk(_records);
        }
        AttendanceChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string BuildKey(AttendanceRecord r)
        => $"{r.EmployeeId.Trim()}|{r.EmployeeName.Trim()}|{r.Date:yyyy-MM-dd}";

    private List<AttendanceRecord> LoadFromDiskOrSeed()
    {
        try
        {
            if (File.Exists(_storagePath))
            {
                string json = File.ReadAllText(_storagePath);
                var loaded = JsonSerializer.Deserialize<List<AttendanceRecord>>(json, JsonOptions);
                if (loaded is not null)
                {
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to default seed if local file is corrupted
        }

        return CreateDefaultSeedRecords();
    }

    private void SaveToDisk(List<AttendanceRecord> records)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_storagePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string json = JsonSerializer.Serialize(records, JsonOptions);
            File.WriteAllText(_storagePath, json);
        }
        catch
        {
            // Ignore disk write errors in restricted environments
        }
    }

    public static List<AttendanceRecord> CreateDefaultSeedRecords()
    {
        var d = new DateTime(2025, 5, 1);
        return
        [
            new("EMP-2026-001", "BB", "Bernadette Balagot", "Supervisor", "MCT Hotel", d, new(8, 15, 0), new(12, 0, 0), new(13, 0, 0), new(19, 30, 0), 150, 15, 10.25, "Withston Street, Warehouse", "Late", "Default Seed"),
            new("EMP-2026-002", "JD", "John Doe", "Front Desk Lead", "MCT Hotel", d, new(7, 50, 0), new(12, 0, 0), new(13, 0, 0), new(19, 30, 0), 150, 0, 10.67, "Withston Street, Warehouse", "Early", "Default Seed"),
            new("EMP-2026-003", "MS", "Maria Santos", "HR Specialist", "MCT Corp", d, new(8, 0, 0), new(12, 0, 0), new(13, 0, 0), new(17, 0, 0), 0, 0, 8.0, "HQ Building, Floor 3", "Early", "Default Seed"),
            new("EMP-2026-004", "AR", "Angelo Reyes", "IT Administrator", "MCT Tech", d, new(8, 15, 0), new(12, 0, 0), new(13, 0, 0), new(17, 30, 0), 30, 15, 8.25, "Server Wing, HQ", "Late", "Default Seed"),
            new("EMP-2026-005", "LC", "Liza Cruz", "Payroll Officer", "MCT Corp", d, new(7, 45, 0), new(12, 0, 0), new(13, 0, 0), new(16, 45, 0), 0, 0, 8.0, "Finance Office, HQ", "Early", "Default Seed"),
            new("EMP-2026-006", "KT", "Kevin Tan", "Warehouse Lead", "MCT Logistics", d, new(7, 55, 0), new(12, 0, 0), new(13, 0, 0), new(18, 15, 0), 75, 0, 9.33, "Depot B, Logistics", "Early", "Default Seed"),
            new("EMP-2026-007", "RG", "Rafael Garcia", "Concierge", "MCT Hotel", d, new(8, 20, 0), new(12, 0, 0), new(13, 0, 0), new(17, 0, 0), 0, 20, 7.67, "Lobby Desk, Hotel", "Late", "Default Seed"),
            new("EMP-2026-008", "CM", "Camille Mendoza", "Senior Accountant", "MCT Corp", d, new(7, 50, 0), new(12, 0, 0), new(13, 0, 0), new(17, 30, 0), 30, 0, 8.67, "Finance Office, HQ", "Early", "Default Seed"),
            new("EMP-2026-009", "DL", "Daniel Lim", "Systems Engineer", "MCT Tech", d, new(8, 10, 0), new(12, 0, 0), new(13, 0, 0), new(18, 0, 0), 60, 10, 8.83, "Tech Hub, Floor 2", "Late", "Default Seed"),
            new("EMP-2026-010", "EV", "Elena Villanueva", "Fleet Coordinator", "MCT Logistics", d, new(7, 50, 0), new(12, 0, 0), new(13, 0, 0), new(18, 0, 0), 60, 0, 9.17, "Dispatch Bay 1", "Early", "Default Seed")
        ];
    }

    /// <summary>
    /// Loads attendance records from PostgreSQL when reachable and replaces the in-memory cache.
    /// </summary>
    public async Task<bool> SyncFromDatabaseAsync(CancellationToken ct = default)
    {
        try
        {
            if (!await Data.DbContextFactory.CanConnectAsync(ct))
            {
                return false;
            }

            var repo = new Data.Repositories.AttendanceRepository();
            var dbRecords = await repo.GetAllAsync(ct);
            if (dbRecords.Count > 0)
            {
                ReplaceAll(dbRecords);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Persists the provided attendance records to PostgreSQL when reachable.
    /// </summary>
    public async Task<bool> PersistToDatabaseAsync(
        IEnumerable<AttendanceRecord> records,
        long recordedByUserId,
        long? companyId = null,
        CancellationToken ct = default)
    {
        try
        {
            long? resolvedCompanyId = companyId ?? AppSession.ActiveCompanyId;
            if (!resolvedCompanyId.HasValue || !await Data.DbContextFactory.CanConnectAsync(ct))
            {
                return false;
            }

            var repo = new Data.Repositories.AttendanceRepository();
            await repo.UpsertBatchAsync(records, recordedByUserId, resolvedCompanyId.Value, ct);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
