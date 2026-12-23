using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Tests;

public class PayrollConfigAndModulesTests : IDisposable
{
    private readonly string _tempDir;

    public PayrollConfigAndModulesTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mct-config-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void PayrollConfigStore_PersistsRulesPeriodsAndAllowances()
    {
        string path = Path.Combine(_tempDir, "payroll-config.json");
        var store = new PayrollConfigStore(path);

        var updated = store.Current with
        {
            WorkingDaysPerMonth = 24,
            OvertimeRateMultiplier = 1.50m,
            UndertimeDeductionMultiplier = 1.20m,
            WithholdingTaxRate = 0.20m
        };
        store.UpdateConfiguration(updated);

        var period = store.CreatePeriod(new DateTime(2025, 5, 16), new DateTime(2025, 5, 31), new DateTime(2025, 5, 31), "End of Month");
        var allowance = store.AddAllowanceRule("Hazard Pay", 1200m, true);

        var reloaded = new PayrollConfigStore(path);
        Assert.Equal(24, reloaded.Current.WorkingDaysPerMonth);
        Assert.Equal(1.50m, reloaded.Current.OvertimeRateMultiplier);
        Assert.Equal(1.20m, reloaded.Current.UndertimeDeductionMultiplier);
        Assert.Equal(0.20m, reloaded.Current.WithholdingTaxRate);
        Assert.Contains(reloaded.GetPeriods(), p => p.Label == period.Label && p.CutoffType == "End of Month");
        Assert.Contains(reloaded.GetAllowances(), a => a.Name == allowance.Name && a.DefaultMonthlyAmount == 1200m && a.IsTaxable);
    }

    [Fact]
    public void DeductionStore_TracksLoansAdvancesAndOtherDeductions()
    {
        string path = Path.Combine(_tempDir, "deductions.json");
        var store = new DeductionStore(path);
        var emp = EmployeeDirectoryService.CreateDefaultEmployees()[2]; // EMP-2026-003 (no seeded deductions)

        store.AddDeduction(emp, DeductionCategory.EmployeeLoan, "Salary Loan", 750m, 7500m);
        store.AddDeduction(emp, DeductionCategory.CashAdvance, "Medical CA", 300m, 900m);
        store.AddDeduction(emp, DeductionCategory.OtherCompanyDeduction, "Lost ID", 150m, 150m);

        var reloaded = new DeductionStore(path);
        var (loans, advances, other) = reloaded.GetTotalsForEmployee(emp.EmployeeId);

        Assert.Equal(750m, loans);
        Assert.Equal(300m, advances);
        Assert.Equal(150m, other);
    }

    [Fact]
    public void AttendanceMetrics_ComputesUndertime_AndUpsertAdjustsRecord()
    {
        var schedule = ShiftScheduleConfig.Standard;
        var (worked, late, undertime, ot, status) = AttendanceCsvImportService.ComputeMetricsForTimes(
            new TimeSpan(8, 0, 0),
            new TimeSpan(12, 0, 0),
            new TimeSpan(13, 0, 0),
            new TimeSpan(15, 30, 0),
            schedule);

        Assert.Equal(6.5, worked);
        Assert.Equal(0, late);
        Assert.Equal(90, undertime);
        Assert.Equal(0, ot);
        Assert.Equal("Early", status);

        string attPath = Path.Combine(_tempDir, "attendance.json");
        var attStore = new AttendanceStore(attPath);
        var adjusted = new AttendanceRecord(
            "EMP-2026-001", "BB", "Bernadette Balagot", "Supervisor", "MCT Hotel",
            new DateTime(2025, 5, 2),
            new TimeSpan(8, 0, 0), new TimeSpan(12, 0, 0), new TimeSpan(13, 0, 0), new TimeSpan(15, 30, 0),
            0, 0, 6.5, "Main Lobby", "Early", "Manual Adjustment", undertime, "Half-day clinic");

        attStore.UpsertRecord(adjusted);
        var summary = attStore.ComputeEmployeeSummary("EMP-2026-001", "Bernadette Balagot");
        Assert.True(summary.TotalUndertimeMinutes >= 90);
    }
}
