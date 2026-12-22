using MCT.PayrollAttendance.Forms.Pages;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Tests;

public class AttendanceImportTests
{
    [Fact]
    public void ImportFromCsvContent_ComputesEarlyLateOvertimeAndAbsentWithGracePeriod()
    {
        string csv = string.Join(Environment.NewLine,
        [
            "EmployeeId,Name,Date,AmIn,AmOut,PmIn,PmOut,Location,Status",
            // On time within 5-min grace (8:05 AM) + 60 min OT (6:00 PM)
            "EMP-2026-001,Bernadette Balagot,2026-05-01,08:05 AM,12:00 PM,01:00 PM,06:00 PM,\"Withston Street, Warehouse\",",
            // Late by 20 mins (8:20 AM > 8:05 AM grace)
            "EMP-2026-002,John Doe,2026-05-01,08:20 AM,12:00 PM,01:00 PM,05:00 PM,Main Gate,",
            // No punches -> Absent
            "EMP-2026-003,Maria Santos,2026-05-01,,,,,HQ Building,"
        ]);

        var result = AttendanceCsvImportService.ImportFromCsvContent(csv, ShiftScheduleConfig.Standard);

        Assert.Equal(3, result.ImportedCount);
        Assert.Equal(0, result.SkippedCount);

        var r1 = result.Records[0];
        Assert.Equal("Early", r1.Status);
        Assert.Equal(0, r1.LateMinutes);
        Assert.Equal(60, r1.OvertimeMinutes);
        Assert.Equal("MCT Hotel", r1.Company); // Enriched from EmployeeDirectoryService
        Assert.Equal("Withston Street, Warehouse", r1.Location);

        var r2 = result.Records[1];
        Assert.Equal("Late", r2.Status);
        Assert.Equal(20, r2.LateMinutes);
        Assert.Equal(0, r2.OvertimeMinutes);

        var r3 = result.Records[2];
        Assert.Equal("Absent", r3.Status);
        Assert.Equal(0, r3.WorkedHours);
    }

    [Fact]
    public void CompanyScopeLoader_ComputeAttendanceSummary_ComputesCountsAndOvertime()
    {
        var sample = AttendanceCsvImportService.ImportFromCsvContent(
            AttendanceCsvImportService.GenerateSampleCsvTemplate());

        var bernaSummary = Services.Operations.CompanyScopeLoader.ComputeAttendanceSummary(
            sample.Records.Where(r => r.EmployeeId == "EMP-2026-001"));
        Assert.Equal(1, bernaSummary.PresentDays);
        Assert.Equal(90, bernaSummary.TotalOvertimeMinutes);

        var lizaSummary = Services.Operations.CompanyScopeLoader.ComputeAttendanceSummary(
            sample.Records.Where(r => r.EmployeeId == "EMP-2026-005"));
        Assert.Equal(1, lizaSummary.AbsentDays);
    }

    [Fact]
    public void ComputeAttendancePayAdjustments_CalculatesOvertimeAndDeductions()
    {
        // BasicSalary = 22,000 => DailyRate = 1,000, HourlyRate = 125
        var summary = new AttendanceSummaryStats(
            PresentDays: 20,
            LateDays: 2,
            EarlyDays: 18,
            AbsentDays: 1,
            LeaveDays: 0,
            AvgWorkHours: 8.0,
            AvgOvertimeMinutes: 15,
            TotalLateMinutes: 60,      // 1 hr late = 125 deduction
            TotalOvertimeMinutes: 120  // 2 hrs OT * 125 * 1.25 = 312.50
        );

        var (overtimePay, attendanceDeduction) = PayrollProcessingControl.ComputeAttendancePayAdjustments(22000m, summary);

        Assert.Equal(312.50m, overtimePay);
        Assert.Equal(1125.00m, attendanceDeduction); // 125 late + 1000 absent
    }
}
