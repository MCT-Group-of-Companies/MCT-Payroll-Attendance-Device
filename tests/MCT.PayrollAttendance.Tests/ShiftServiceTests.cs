using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Tests;

/// <summary>A company's shifts, who works them, and what a change does to days already recorded. The current cutoff is Dec 16-31, 2026.</summary>
public sealed class ShiftServiceTests : PayrollTestBase
{
    private static readonly ShiftTimes Early = new(7 * 60, 16 * 60, 12 * 60, 60);
    private static readonly ShiftTimes Long = new(7 * 60, 18 * 60, 12 * 60, 60);
    private static readonly ShiftTimes Night = new(22 * 60, 6 * 60, 2 * 60, 60);

    private async Task<long> AddAsync(World w, string name, ShiftTimes times)
    {
        var result = await _shifts.SaveAsync(w.SupA, w.CompanyA, new SaveShiftRequest(null, name, times));
        Ok(result);
        return result.Data!.ShiftId;
    }

    private async Task<IReadOnlyList<ShiftDto>> ShiftsAsync(string token, long companyId) => (await _shifts.ListAsync(token, companyId)).Data!;

    private Task<ServiceResult<EmployeeDto>> AssignAsync(World w, long? shiftId, decimal rate = 1000m) =>
        _employees.UpdateAsync(w.SupA, w.EmployeeA, new UpdateEmployeeRequest(w.CompanyA, "EMP-A", "Ana", null, rate, "ACTIVE", w.CompanyA, ShiftId: shiftId));

    /// <summary>A day with punches, stored as the standard shift would.</summary>
    private async Task PunchAsync(World w, DateOnly date, string? timeIn, string? timeOut)
    {
        TimeOnly? first = timeIn is null ? null : TimeOnly.Parse(timeIn);
        TimeOnly? last = timeOut is null ? null : TimeOnly.Parse(timeOut);
        var day = new AttendanceEntity
        {
            CompanyId = w.CompanyA, EmployeeId = w.EmployeeA, AttendanceDate = date, AmIn = first, PmOut = last, ScheduledMinutes = 480
        };
        PunchMetrics.Compute(first, null, null, last, ShiftTimes.Standard, SettingsSnapshot.Defaults).ApplyTo(day);
        await using var db = NewDb();
        db.AttendanceRecords.Add(day);
        await db.SaveChangesAsync();
    }

    private async Task<AttendanceEntity> DayAsync(DateOnly date)
    {
        await using var db = NewDb();
        return await db.AttendanceRecords.AsNoTracking().SingleAsync(a => a.AttendanceDate == date);
    }

    [Fact]
    public async Task EveryCompany_StartsWithOneDefaultShift_AndNewEmployeesGetIt()
    {
        World w = await SeedAsync();
        ShiftDto first = Assert.Single(await ShiftsAsync(w.SupA, w.CompanyA));
        Assert.Equal(("Shift 1", ShiftTimes.Standard, true, 1), (first.Name, first.Times, first.IsDefault, first.EmployeeCount));
        Assert.NotEqual(first.ShiftId, Assert.Single(await ShiftsAsync(w.SupB, w.CompanyB)).ShiftId);

        long night = await AddAsync(w, "Night", Night);
        Ok(await _shifts.SetDefaultAsync(w.SupA, w.CompanyA, night));
        Assert.Equal([night], (await ShiftsAsync(w.SupA, w.CompanyA)).Where(s => s.IsDefault).Select(s => s.ShiftId));
        EmployeeDto added = (await _employees.CreateAsync(w.SupA, new CreateEmployeeRequest(w.CompanyA, "EMP-N", "Nena", null, 700m))).Data!;
        Assert.Equal((night, "Night"), (added.ShiftId, added.ShiftName));

        // Someone already on another shift stays there.
        Assert.Equal(first.ShiftId, (await _employees.ListAsync(w.SupA, w.CompanyA, isActiveCompanyContext: true)).Data!.Single(e => e.EmployeeId == w.EmployeeA).ShiftId);
    }

    [Fact]
    public async Task SamePunches_OnTwoShifts_GiveDifferentLateOvertimeAndHourlyPay()
    {
        World w = await SeedAsync();
        await PunchAsync(w, CutoffStart, "08:00", "18:00");
        PayrollResult before = (await _runs.GetAsync(w.SupA, w.CompanyA)).Data!.Rows[0].Pay;
        Assert.Equal((156.25m, 0m), (before.OvertimePay, before.AttendanceDeduction)); // 1,000 / 8 x 1.25

        long shift = await AddAsync(w, "Long", Long);
        var moved = await AssignAsync(w, shift);
        Ok(moved);
        Assert.Equal(new RecalculationResult(1, 0), moved.Data!.Recalculated);
        PayrollResult after = (await _runs.GetAsync(w.SupA, w.CompanyA)).Data!.Rows[0].Pay;
        Assert.Equal((0m, 100m), (after.OvertimePay, after.AttendanceDeduction)); // late one hour: 1,000 / 10

        // Saving again without changing the shift works nothing out again.
        Assert.Null((await AssignAsync(w, null)).Data!.Recalculated);
        Assert.Equal(shift, (await AssignAsync(w, null)).Data!.ShiftId);
    }

    [Fact]
    public async Task Correction_OnANightShift_CountsWorkAcrossMidnight()
    {
        World w = await SeedAsync();
        await PunchAsync(w, CutoffStart, null, null);
        Ok(await AssignAsync(w, await AddAsync(w, "Night", Night)));
        Ok(await _attendance.AdjustAsync(w.SupA, w.CompanyA, new AdjustAttendanceRequest(
            "EMP-A", CutoffStart, new TimeOnly(22, 15), null, null, new TimeOnly(6, 30), "Forgot to clock in")));

        AttendanceEntity day = await DayAsync(CutoffStart);
        Assert.Equal(("PRESENT", 15, 0.5m, 0m, 405, 420),
            (day.AttendanceStatus, day.LateMinutes, day.OvertimeHours, day.UndertimeHours, day.NightMinutes, day.ScheduledMinutes));
    }

    [Fact]
    public async Task NewHours_RecalculateOpenDaysOnly_AndKeepApprovedPay()
    {
        World w = await SeedAsync();
        var november = new DateOnly(2026, 11, 16);
        for (int i = 0; i < 3; i++)
        {
            await PunchAsync(w, november.AddDays(i), "08:30", "18:00");
        }
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, november));
        PayrollResult approved = (await _runs.GetAsync(w.SupA, w.CompanyA, november)).Data!.Rows[0].Pay;

        await PunchAsync(w, CutoffStart, "08:00", "17:00");
        await PunchAsync(w, CutoffStart.AddDays(1), "08:00", null);
        await PunchAsync(w, CutoffStart.AddDays(2), null, null);
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart.AddDays(5));
        await using (var db = NewDb())
        {
            await db.AttendanceRecords.Where(a => a.AttendanceDate == CutoffStart.AddDays(5)).ExecuteUpdateAsync(s => s.SetProperty(a => a.IsProjected, true));
        }

        ShiftDto shift = Assert.Single(await ShiftsAsync(w.SupA, w.CompanyA));
        var saved = await _shifts.SaveAsync(w.SupA, w.CompanyA, new SaveShiftRequest(shift.ShiftId, shift.Name, Long));
        Ok(saved);
        Assert.Equal(new RecalculationResult(4, 1), saved.Data!.Recalculated);

        AttendanceEntity worked = await DayAsync(CutoffStart);
        Assert.Equal((60, 1m, 600), (worked.LateMinutes, worked.UndertimeHours, worked.ScheduledMinutes));
        AttendanceEntity unconfirmed = await DayAsync(CutoffStart.AddDays(1));
        Assert.Equal(("UNCONFIRMED", 600), (unconfirmed.AttendanceStatus, unconfirmed.ScheduledMinutes));
        AttendanceEntity absent = await DayAsync(CutoffStart.AddDays(2));
        Assert.Equal(("ABSENT", 0m, 600), (absent.AttendanceStatus, absent.DaysWorked, absent.ScheduledMinutes));
        AttendanceEntity projected = await DayAsync(CutoffStart.AddDays(5));
        Assert.Equal(("PRESENT", 1m, 600), (projected.AttendanceStatus, projected.DaysWorked, projected.ScheduledMinutes));

        // The approved payroll is the same now, and also after it is opened again.
        AttendanceEntity old = await DayAsync(november);
        Assert.Equal((30, 1m, 480), (old.LateMinutes, old.OvertimeHours, old.ScheduledMinutes));
        PayrollResult still = (await _runs.GetAsync(w.SupA, w.CompanyA, november)).Data!.Rows[0].Pay;
        Assert.Equal(approved.Lines, still.Lines);
        Ok(await _runs.ReopenAsync(w.SupA, w.CompanyA, november));
        PayrollResult reopened = (await _runs.GetAsync(w.SupA, w.CompanyA, november)).Data!.Rows[0].Pay;
        Assert.Equal((approved.OvertimePay, approved.AttendanceDeduction, approved.NetPay), (reopened.OvertimePay, reopened.AttendanceDeduction, reopened.NetPay));

        await using var check = NewDb();
        Assert.Equal(1, await check.AuditLogs.CountAsync(a => a.Action == "RECALCULATE" && a.CompanyId == w.CompanyA));
    }

    [Fact]
    public async Task RenamingAShiftOrChangingTheDefault_RecalculatesNothing()
    {
        World w = await SeedAsync();
        await PunchAsync(w, CutoffStart, "08:30", "17:00");
        ShiftDto shift = Assert.Single(await ShiftsAsync(w.SupA, w.CompanyA));
        var renamed = await _shifts.SaveAsync(w.SupA, w.CompanyA, new SaveShiftRequest(shift.ShiftId, "Day", shift.Times));
        Assert.Equal(RecalculationResult.None, renamed.Data!.Recalculated);
        Ok(await _shifts.SetDefaultAsync(w.SupA, w.CompanyA, await AddAsync(w, "Early", Early)));
        await using var db = NewDb();
        Assert.False(await db.AuditLogs.AnyAsync(a => a.Action == "RECALCULATE"));
        Assert.Contains((await _config.GetHistoryAsync(w.SupA, w.CompanyA)).Data!, h => h.Area == "shifts" && h.NewValues!.Contains("Day"));
        Assert.DoesNotContain((await _config.GetHistoryAsync(w.SupB, w.CompanyB)).Data!, h => h.Area == "shifts" && h.NewValues!.Contains("Day"));
    }

    [Fact]
    public async Task Names_AreUniquePerCompany_AndTimesAreChecked()
    {
        World w = await SeedAsync();
        Assert.Equal(ServiceErrorCode.Conflict, (await _shifts.SaveAsync(w.SupA, w.CompanyA, new SaveShiftRequest(null, " shift 1 ", Early))).ErrorCode);
        Assert.Equal(ServiceErrorCode.ValidationError, (await _shifts.SaveAsync(w.SupA, w.CompanyA, new SaveShiftRequest(null, "  ", Early))).ErrorCode);
        Assert.Equal(ServiceErrorCode.ValidationError, (await _shifts.SaveAsync(w.SupA, w.CompanyA, new SaveShiftRequest(null, "Bad", Early with { End = Early.Start }))).ErrorCode);
        Ok(await _shifts.SaveAsync(w.SupB, w.CompanyB, new SaveShiftRequest(null, "Early", Early)));
        await AddAsync(w, "Early", Early);
    }

    [Fact]
    public async Task Remove_RefusesTheDefaultAndShiftsWithEmployees_AndNamesThem()
    {
        World w = await SeedAsync();
        long first = Assert.Single(await ShiftsAsync(w.SupA, w.CompanyA)).ShiftId;
        Assert.Contains("default", (await _shifts.RemoveAsync(w.SupA, w.CompanyA, first)).Message);

        long early = await AddAsync(w, "Early", Early);
        for (int i = 1; i <= 7; i++)
        {
            // Someone inactive still counts, because they can be made active again.
            Ok(await _employees.CreateAsync(w.SupA, new CreateEmployeeRequest(
                w.CompanyA, $"EMP-{i}", $"Person {i}", null, 700m, i == 1 ? "INACTIVE" : "ACTIVE", ShiftId: early)));
        }
        var refused = await _shifts.RemoveAsync(w.SupA, w.CompanyA, early);
        Assert.Equal(ServiceErrorCode.Conflict, refused.ErrorCode);
        Assert.Contains("Person 1, Person 2, Person 3, Person 4, Person 5, and 2 more", refused.Message);

        long unused = await AddAsync(w, "Unused", Night);
        Ok(await _shifts.RemoveAsync(w.SupA, w.CompanyA, unused));
        Assert.Equal([first, early], (await ShiftsAsync(w.SupA, w.CompanyA)).Select(s => s.ShiftId));
    }

    [Fact]
    public async Task OnlyTheCompanysSupervisor_CanChangeShifts_AndAnAdminSeesNamesAndHours()
    {
        World w = await SeedAsync();
        long shift = Assert.Single(await ShiftsAsync(w.SupA, w.CompanyA)).ShiftId;
        foreach (string token in new[] { w.Admin, w.SupB })
        {
            Assert.Equal(ServiceErrorCode.Forbidden, (await _shifts.ListAsync(token, w.CompanyA)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _shifts.SaveAsync(token, w.CompanyA, new SaveShiftRequest(shift, "Shift 1", Early))).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _shifts.SetDefaultAsync(token, w.CompanyA, shift)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _shifts.RemoveAsync(token, w.CompanyA, shift)).ErrorCode);
        }
        Assert.Equal("Shift 1", Assert.Single((await _shifts.ListOptionsAsync(w.Admin, w.CompanyA)).Data!).Name);
        Assert.Equal(ServiceErrorCode.Forbidden, (await _shifts.ListOptionsAsync(w.SupB, w.CompanyA)).ErrorCode);

        // Company B can neither open Company A's shift by its id nor give it to someone.
        Assert.Equal(ServiceErrorCode.NotFound, (await _shifts.SaveAsync(w.SupB, w.CompanyB, new SaveShiftRequest(shift, "Taken", Early))).ErrorCode);
        Assert.Equal(ServiceErrorCode.NotFound, (await _shifts.RemoveAsync(w.SupB, w.CompanyB, shift)).ErrorCode);
        Assert.False((await _employees.CreateAsync(w.SupB, new CreateEmployeeRequest(w.CompanyB, "EMP-X", "Xena", null, 700m, ShiftId: shift))).IsSuccess);
        long other = Assert.Single(await ShiftsAsync(w.SupB, w.CompanyB)).ShiftId;
        Assert.False((await AssignAsync(w, other)).IsSuccess);
    }

    [Fact]
    public async Task MovingToAnotherCompany_StartsOnItsDefaultShift()
    {
        World w = await SeedAsync();
        Ok(await AssignAsync(w, await AddAsync(w, "Early", Early)));
        long target = Assert.Single(await ShiftsAsync(w.SupB, w.CompanyB)).ShiftId;
        Ok(await _employees.ReassignCompanyAsync(w.Admin, w.EmployeeA, w.CompanyB, false));
        await using var db = NewDb();
        Assert.Equal((w.CompanyB, target), await db.Employees
            .Where(e => e.EmployeeId == w.EmployeeA)
            .Select(e => new ValueTuple<long, long>(e.EmployeeCompanies.Select(ec => ec.CompanyId).Single(), e.ShiftId!.Value))
            .SingleAsync());
    }

    [Fact]
    public async Task DeletingACompany_RemovesItsShiftsAndFreesItsPeople()
    {
        World w = await SeedAsync();
        Ok(await _companies.DeleteAsync(w.Admin, w.CompanyA));
        await using var db = NewDb();
        Assert.Equal(w.CompanyB, (await db.Shifts.SingleAsync()).CompanyId);
        Assert.False(await db.Employees.AnyAsync(e => e.EmployeeCompanies.Any(ec => ec.CompanyId == w.CompanyA)));
    }

    [Fact]
    public async Task SavedPayrolls_KeepTheirPayday()
    {
        World w = await SeedAsync();
        await ApproveCurrentCutoffAsync(w.SupA, w.CompanyA, w.EmployeeA);
        var payday = new DateOnly(2027, 1, 5); // set by the payday delay that existed before
        await using (var db = NewDb())
        {
            await db.PayrollPeriods.Where(p => p.CompanyId == w.CompanyA || p.CompanyId == null).ExecuteUpdateAsync(s => s.SetProperty(p => p.PayDate, payday));
        }
        Assert.Equal(payday, (await _runs.GetAsync(w.SupA, w.CompanyA, CutoffStart)).Data!.Period.PayDate);
        Assert.Equal(payday, (await _runs.ListPeriodsAsync(w.SupA, w.CompanyA)).Data!.Single(p => p.Start == CutoffStart).PayDate);
        Assert.Equal(new DateOnly(2026, 12, 31), (await _runs.GetAsync(w.SupB, w.CompanyB, CutoffStart)).Data!.Period.PayDate);
    }
}
