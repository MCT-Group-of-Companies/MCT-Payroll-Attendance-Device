using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Operations;

namespace MCT.PayrollAttendance.Tests;

public sealed class AttendanceImportTests : PayrollTestBase
{
    [Fact]
    public async Task Import_UsesTheShiftOfEachEmployee()
    {
        World w = await SeedAsync();
        long late = (await _shifts.SaveAsync(w.SupA, w.CompanyA, new SaveShiftRequest(null, "Shift 2", new ShiftTimes(600, 1200, 840, 60)))).Data!.ShiftId;
        Ok(await _employees.CreateAsync(w.SupA, new CreateEmployeeRequest(w.CompanyA, "EMP-L", "Lea", null, 1000m, ShiftId: late)));

        string file = Path.Combine(Path.GetTempPath(), $"mct-import-{Guid.NewGuid():N}.csv");
        try
        {
            await File.WriteAllLinesAsync(file,
            [
                "EmployeeId,Name,Date,AmIn,AmOut,PmIn,PmOut,Location,Status",
                "EMP-A,Ana,2026-12-16,10:00 AM,12:00 PM,01:00 PM,06:00 PM,\"Main Gate, North\",",
                "EMP-L,Lea,2026-12-16,10:00 AM,02:00 PM,03:00 PM,06:00 PM,Main Gate,",
                "EMP-B,Ben,2026-12-16,08:00 AM,12:00 PM,01:00 PM,05:00 PM,Main Gate,",
                "EMP-A,Ana,2026-12-17,,,,,Main Gate,"
            ]);
            var result = await _attendance.ImportAsync(w.SupA, w.CompanyA, null, file);
            Ok(result);
            Assert.Equal((3, 1), (result.Data!.ImportedCount, result.Data.FailedCount));
            Assert.Contains("different company", Assert.Single(result.Data.RowErrors).Reason);
        }
        finally
        {
            File.Delete(file);
        }

        await using var db = NewDb();
        var days = await db.AttendanceRecords.OrderBy(a => a.AttendanceDate).ThenBy(a => a.Employee.EmployeeCode)
            .Select(a => new { a.AttendanceStatus, a.LateMinutes, a.OvertimeHours, a.UndertimeHours, a.ScheduledMinutes }).ToListAsync();
        Assert.Equal(("PRESENT", 120, 1m, 0m, 480), (days[0].AttendanceStatus, days[0].LateMinutes, days[0].OvertimeHours, days[0].UndertimeHours, days[0].ScheduledMinutes));
        Assert.Equal(("PRESENT", 0, 0m, 2m, 540), (days[1].AttendanceStatus, days[1].LateMinutes, days[1].OvertimeHours, days[1].UndertimeHours, days[1].ScheduledMinutes));
        Assert.Equal(("ABSENT", 480), (days[2].AttendanceStatus, days[2].ScheduledMinutes));
    }

    [Fact]
    public async Task ListByCompany_CanBeLimitedToDatesAndOneEmployee()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 5);

        var all = await _attendance.ListByCompanyAsync(w.SupA, w.CompanyA);
        var some = await _attendance.ListByCompanyAsync(
            w.SupA, w.CompanyA, from: CutoffStart.AddDays(1), to: CutoffStart.AddDays(3), employeeCode: "EMP-A");
        var nobody = await _attendance.ListByCompanyAsync(w.SupA, w.CompanyA, employeeCode: "EMP-B");

        Assert.Equal(5, all.Data!.Count);
        Assert.Equal([19, 18, 17], some.Data!.Select(r => r.Date.Day));
        Assert.Empty(nobody.Data!);
    }

    [Fact]
    public void ParseCsvLine_KeepsCommasInsideQuotes()
    {
        string[] lines = TabularAttendanceFileParser.GenerateSampleCsvTemplate().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(6, lines.Length);
        Assert.Equal("Withston Street, Warehouse", TabularAttendanceFileParser.ParseCsvLine(lines[1])[9]);
        Assert.All(lines, line => Assert.Equal(10, TabularAttendanceFileParser.ParseCsvLine(line).Count));
    }

    [Fact]
    public void ComputeAttendanceSummary_CountsDaysAndOvertime()
    {
        AttendanceSummaryStatsCheck(CompanyScopeLoader.ComputeAttendanceSummary([Day(16, overtime: 90), Day(17, worked: 0m)]));

        static void AttendanceSummaryStatsCheck(Models.AttendanceSummaryStats stats) =>
            Assert.Equal((1, 1, 90), (stats.PresentDays, stats.AbsentDays, stats.TotalOvertimeMinutes));
    }
}
