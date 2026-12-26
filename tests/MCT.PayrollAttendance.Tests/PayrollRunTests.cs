using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Tests;

/// <summary>Saved payrolls: edits, approval, release, loans, and 13th month. The current cutoff is Dec 16-31, 2026.</summary>
public sealed class PayrollRunTests : PayrollTestBase
{
    private Task AddDayAsync(long companyId, long employeeId, int day, string status = "PRESENT", decimal worked = 1m, int count = 1) =>
        AddDaysAsync(companyId, employeeId, new DateOnly(2026, 12, day), count, status, worked);

    /// <summary>Marks any remaining unrecorded working days in the cutoff as ABSENT (0 pay) so ReleaseAsync's unconfirmed guard passes.</summary>
    private async Task FillRemainingCutoffDaysAbsentAsync(long companyId, long employeeId, DateOnly periodStart)
    {
        DateOnly periodEnd = periodStart.Day == 1
            ? new DateOnly(periodStart.Year, periodStart.Month, 15)
            : new DateOnly(periodStart.Year, periodStart.Month, DateTime.DaysInMonth(periodStart.Year, periodStart.Month));

        await using var db = NewDb();
        var existing = (await db.AttendanceRecords
            .Where(a => a.CompanyId == companyId && a.EmployeeId == employeeId && a.AttendanceDate >= periodStart && a.AttendanceDate <= periodEnd)
            .Select(a => a.AttendanceDate)
            .ToListAsync()).ToHashSet();

        for (DateOnly d = periodStart; d <= periodEnd; d = d.AddDays(1))
        {
            if (!existing.Contains(d))
            {
                db.AttendanceRecords.Add(new AttendanceEntity
                {
                    CompanyId = companyId,
                    EmployeeId = employeeId,
                    AttendanceDate = d,
                    AttendanceStatus = "ABSENT",
                    DaysWorked = 0m
                });
            }
        }
        await db.SaveChangesAsync();
    }

    private async Task<PayrollSheet> SheetAsync(string token, long companyId, DateOnly? start = null)
    {
        var result = await _runs.GetAsync(token, companyId, start);
        Assert.True(result.IsSuccess, result.Message);
        return result.Data!;
    }

    [Fact]
    public async Task ApprovedPayroll_KeepsItsAmountsWhenSalaryRulesAndNamesChange()
    {
        World w = await SeedAsync();
        await AddDayAsync(w.CompanyA, w.EmployeeA, 16, count: 3);
        await AddDayAsync(w.CompanyA, w.EmployeeA, 21, "ABSENT", 0m);
        await using (var db = NewDb())
        {
            await db.AttendanceRecords.Where(a => a.AttendanceDate == CutoffStart).ExecuteUpdateAsync(s => s.SetProperty(x => x.LateMinutes, 60));
        }
        Ok(await _config.SaveItemAsync(w.SupA, w.CompanyA, new SaveItemRequest(
            null, "Uniform", false, "EVERY_PERIOD", "FIXED", 150m, "ALL", true, null, [])));

        PayrollResult before = Assert.Single((await SheetAsync(w.SupA, w.CompanyA)).Rows).Pay;
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        await using (var db = NewDb())
        {
            await db.EmployeeSalaries.Where(s => s.EmployeeId == w.EmployeeA).ExecuteUpdateAsync(s => s.SetProperty(x => x.BasicSalary, 99999m));
            await db.PayrollItemTypes.Where(t => t.CompanyId == w.CompanyA).ExecuteUpdateAsync(s => s.SetProperty(x => x.ItemName, "Renamed"));
        }

        PayrollSheet saved = await SheetAsync(w.SupA, w.CompanyA);
        PayrollResult after = Assert.Single(saved.Rows).Pay;
        Assert.Equal(PayrollState.Approved, saved.State);
        Assert.Equal((before.GrossPay, before.TotalDeductions, before.NetPay, before.EmployerContributions, before.BasicEarned),
            (after.GrossPay, after.TotalDeductions, after.NetPay, after.EmployerContributions, after.BasicEarned));
        Assert.Equal(before.Lines.Select(l => (l.Code, l.Label, l.Amount)), after.Lines.Select(l => (l.Code, l.Code == "BASIC" ? before.Lines[0].Label : l.Label, l.Amount)));
        Assert.Equal(150m, after.CompanyDeductions);
        Assert.Equal((3000m, 125m), (after.BasicPay, after.AttendanceDeduction));
        Assert.Equal(PayrollState.Open, (await SheetAsync(w.SupB, w.CompanyB)).State);
    }

    [Fact]
    public async Task Payroll_MovesFromOpenToApprovedToReleased_AndIsThenFinal()
    {
        World w = await SeedAsync();
        await AddDayAsync(w.CompanyA, w.EmployeeA, 16, count: 3);
        await FillRemainingCutoffDaysAbsentAsync(w.CompanyA, w.EmployeeA, CutoffStart);
        Assert.False((await _runs.ReleaseAsync(w.SupA, w.CompanyA, CutoffStart)).IsSuccess);
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        Assert.False((await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart)).IsSuccess);
        Assert.False((await _runs.SaveEditsAsync(w.SupA, w.CompanyA, CutoffStart, w.EmployeeA, new PayrollAdjustments(Bonus: 1m))).IsSuccess);

        Ok(await _runs.ReopenAsync(w.SupA, w.CompanyA, CutoffStart));
        Assert.Equal(PayrollState.Open, (await SheetAsync(w.SupA, w.CompanyA)).State);
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        Ok(await _runs.ReleaseAsync(w.SupA, w.CompanyA, CutoffStart));

        Assert.False((await _runs.ReopenAsync(w.SupA, w.CompanyA, CutoffStart)).IsSuccess);
        Assert.Equal(PayrollState.Released, (await SheetAsync(w.SupA, w.CompanyA)).State);
        Assert.Equal(PayrollState.Released, Assert.Single((await _runs.ListForEmployeeAsync(w.SupA, w.CompanyA, w.EmployeeA)).Data!).State);
        Assert.Empty((await _runs.ListForEmployeeAsync(w.SupA, w.CompanyA, w.EmployeeB)).Data!);

        await using var db = NewDb();
        Assert.Equal(["APPROVE", "REOPEN", "APPROVE", "RELEASE"], await db.AuditLogs
            .Where(a => a.Module == PayrollRunService.AuditModulePayroll && a.CompanyId == w.CompanyA)
            .OrderBy(a => a.AuditId).Select(a => a.Action).ToListAsync());
    }

    [Fact]
    public async Task ManualEdits_AreSavedUsedAtApprovalAndCanBeCleared()
    {
        World w = await SeedAsync();
        var edits = new PayrollAdjustments(OvertimePay: 500m, AttendanceDeduction: 0m, Bonus: 250m, Remarks: "Holiday bonus");
        await AddDayAsync(w.CompanyA, w.EmployeeA, 16, count: 3);
        Assert.False((await _runs.SaveEditsAsync(w.SupA, w.CompanyA, CutoffStart, w.EmployeeA, new PayrollAdjustments(Bonus: -1m))).IsSuccess);
        Assert.False((await _runs.SaveEditsAsync(w.SupA, w.CompanyA, CutoffStart, w.EmployeeB, edits)).IsSuccess);
        Ok(await _runs.SaveEditsAsync(w.SupA, w.CompanyA, CutoffStart, w.EmployeeA, edits));

        PayrollRow row = Assert.Single((await SheetAsync(w.SupA, w.CompanyA)).Rows);
        Assert.Equal(edits, row.Edits);
        Assert.Equal((500m, 0m, 250m), (row.Pay.OvertimePay, row.Pay.AttendanceDeduction, row.Pay.Bonus));

        Ok(await _runs.SaveEditsAsync(w.SupA, w.CompanyA, CutoffStart, w.EmployeeA, PayrollAdjustments.None));
        Assert.False(Assert.Single((await SheetAsync(w.SupA, w.CompanyA)).Rows).IsEdited);
        Ok(await _runs.SaveEditsAsync(w.SupA, w.CompanyA, CutoffStart, w.EmployeeA, edits));
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        Assert.Equal(750m, Assert.Single((await SheetAsync(w.SupA, w.CompanyA)).Rows).Pay.GrossPay - 3000m);
    }

    [Fact]
    public async Task Attendance_MustBeConfirmedBeforeApproval_AndIsLockedAfter()
    {
        World w = await SeedAsync();
        var date = new DateOnly(2026, 12, 16);
        await AddDayAsync(w.CompanyA, w.EmployeeA, 16, "UNCONFIRMED", 0m);
        var blocked = await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart);
        Assert.False(blocked.IsSuccess);
        Assert.Contains("Dec 16", blocked.Message);

        AdjustAttendanceRequest Fix(string? amIn, string? pmOut) => new(
            "EMP-A", date, amIn is null ? null : TimeOnly.Parse(amIn), null, null, pmOut is null ? null : TimeOnly.Parse(pmOut), "Forgot to clock out");
        Assert.False((await _attendance.AdjustAsync(w.SupA, w.CompanyA, Fix("08:00", null))).IsSuccess);
        Assert.Equal(ServiceErrorCode.Forbidden, (await _attendance.AdjustAsync(w.SupB, w.CompanyA, Fix("08:00", "17:00"))).ErrorCode);
        Ok(await _attendance.AdjustAsync(w.SupA, w.CompanyA, Fix("08:30", "18:00")));
        AttendanceRecord day = Assert.Single((await _attendance.ListByCompanyAsync(w.SupA, w.CompanyA)).Data!);
        Assert.Equal(("Late", 30, 60), (day.Status, day.LateMinutes, day.OvertimeMinutes));

        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        Assert.Equal(ServiceErrorCode.Conflict, (await _attendance.AdjustAsync(w.SupA, w.CompanyA, Fix(null, null))).ErrorCode);
    }

    [Fact]
    public async Task Loan_BalanceGoesDownOnlyWhenPayrollIsReleased_UntilItIsPaid()
    {
        World w = await SeedAsync();
        Assert.False((await _loans.CreateAsync(w.SupA, w.CompanyA, new CreateLoanRequest(w.EmployeeB, "LOAN", "Other company", 1000m, 400m, false))).IsSuccess);
        Assert.False((await _loans.CreateAsync(w.SupA, w.CompanyA, new CreateLoanRequest(w.EmployeeA, "LOAN", "Too much", 100m, 400m, false))).IsSuccess);
        Ok(await _loans.CreateAsync(w.SupA, w.CompanyA, new CreateLoanRequest(w.EmployeeA, "LOAN", "Salary loan", 1000m, 400m, false)));
        Assert.Empty((await _loans.ListAsync(w.SupB, w.CompanyB)).Data!);

        DateOnly[] starts = [CutoffStart, new(2027, 1, 1), new(2027, 1, 16), new(2027, 2, 1)];
        foreach (DateOnly start in starts)
        {
            await AddDaysAsync(w.CompanyA, w.EmployeeA, start, 3);
            await FillRemainingCutoffDaysAbsentAsync(w.CompanyA, w.EmployeeA, start);
        }
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        LoanDto loan = Assert.Single((await _loans.ListAsync(w.SupA, w.CompanyA)).Data!);
        Assert.Equal(1000m, loan.Balance);
        Assert.False((await _loans.SetStatusAsync(w.SupA, w.CompanyA, loan.DeductionId, "SUSPENDED")).IsSuccess);
        Ok(await _runs.ReopenAsync(w.SupA, w.CompanyA, CutoffStart));

        (decimal Paid, decimal Balance, string Status)[] expected = [(400m, 600m, "ACTIVE"), (400m, 200m, "ACTIVE"), (200m, 0m, "PAID"), (0m, 0m, "PAID")];
        for (int i = 0; i < starts.Length; i++)
        {
            _clock.Now = new DateTimeOffset(starts[i].ToDateTime(new TimeOnly(4, 0)), TimeSpan.Zero).AddDays(6);
            string token = await LoginAsync("a@mct.local");
            Assert.Equal(expected[i].Paid, Assert.Single((await SheetAsync(token, w.CompanyA)).Rows).Pay.Lines.Where(l => l.Code == "LOAN").Sum(l => l.Amount));
            Ok(await _runs.ApproveAsync(token, w.CompanyA, starts[i]));
            Ok(await _runs.ReleaseAsync(token, w.CompanyA, starts[i]));
            loan = Assert.Single((await _loans.ListAsync(token, w.CompanyA)).Data!);
            Assert.Equal((expected[i].Balance, expected[i].Status), (loan.Balance, loan.Status));
        }
    }

    [Fact]
    public async Task CompanyWithReleasedPayrollAndLoan_CanStillBeDeleted_WithoutTouchingTheOther()
    {
        World w = await SeedAsync();
        foreach ((string token, long company, long employee) in new[] { (w.SupA, w.CompanyA, w.EmployeeA), (w.SupB, w.CompanyB, w.EmployeeB) })
        {
            Ok(await _loans.CreateAsync(token, company, new CreateLoanRequest(employee, "LOAN", "Salary loan", 1000m, 400m, false)));
            Ok(await _config.SaveHolidayAsync(token, company, new DateOnly(2026, 12, 25), "Christmas Day", HolidayType.Regular));
            await AddDaysAsync(company, employee, CutoffStart, 3);
            await FillRemainingCutoffDaysAbsentAsync(company, employee, CutoffStart);
            Ok(await _runs.ApproveAsync(token, company, CutoffStart));
            Ok(await _runs.ReleaseAsync(token, company, CutoffStart));
        }

        Ok(await _companies.DeleteAsync(w.Admin, w.CompanyA));
        await using var db = NewDb();
        Assert.Equal(w.CompanyB, (await db.Payrolls.SingleAsync()).CompanyId);
        Assert.Equal(w.CompanyB, (await db.Holidays.SingleAsync()).CompanyId);
        Assert.Equal(PayrollState.Released, (await SheetAsync(w.SupB, w.CompanyB)).State);
    }

    [Fact]
    public async Task ThirteenthMonth_IsBasicPayEarnedInApprovedPayrollsDividedByTwelve()
    {
        World w = await SeedAsync();
        await AddDayAsync(w.CompanyA, w.EmployeeA, 16, count: 3);
        await AddDayAsync(w.CompanyA, w.EmployeeA, 21, "ABSENT", 0m);
        Assert.Empty((await _runs.GetThirteenthMonthAsync(w.SupA, w.CompanyA, 2026)).Data!.Rows);
        Ok(await _runs.SaveEditsAsync(w.SupA, w.CompanyA, CutoffStart, w.EmployeeA, new PayrollAdjustments(OvertimePay: 900m, Bonus: 900m)));
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));

        ThirteenthMonthReport report = (await _runs.GetThirteenthMonthAsync(w.SupA, w.CompanyA, 2026)).Data!;
        ThirteenthMonthRow row = Assert.Single(report.Rows);
        Assert.Equal((1, 3000m, 250m), (report.CutoffsCovered, row.BasicEarned, row.Amount));
        Assert.Empty((await _runs.GetThirteenthMonthAsync(w.SupA, w.CompanyA, 2025)).Data!.Rows);
    }

    [Fact]
    public async Task Holidays_ApplyOnlyToTheCompanyThatAddedThem()
    {
        World w = await SeedAsync();
        var day = new DateOnly(2026, 12, 25);
        Ok(await _config.SaveHolidayAsync(w.SupA, w.CompanyA, day, "Christmas Day", HolidayType.Regular));
        Assert.Equal(HolidayType.Regular, (await RulesAsync(w.SupA, w.CompanyA)).Holidays[day]);
        Assert.Empty((await RulesAsync(w.SupB, w.CompanyB)).Holidays);
        Assert.Empty((await _config.ListHolidaysAsync(w.SupB, w.CompanyB, 2026)).Data!);
        long id = Assert.Single((await _config.ListHolidaysAsync(w.SupA, w.CompanyA, 2026)).Data!).HolidayId;
        Assert.False((await _config.DeleteHolidayAsync(w.SupB, w.CompanyB, id)).IsSuccess);
        Ok(await _config.DeleteHolidayAsync(w.SupA, w.CompanyA, id));
    }

    [Fact]
    public async Task AdminAndOtherCompaniesSupervisor_CannotUsePayrollLoansOrHolidays()
    {
        World w = await SeedAsync();
        foreach (string token in new[] { w.Admin, w.SupB })
        {
            Assert.Equal(ServiceErrorCode.Forbidden, (await _runs.GetAsync(token, w.CompanyA)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _runs.ApproveAsync(token, w.CompanyA, CutoffStart)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _runs.ReopenAsync(token, w.CompanyA, CutoffStart)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _runs.ReleaseAsync(token, w.CompanyA, CutoffStart)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _runs.GetThirteenthMonthAsync(token, w.CompanyA, 2026)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _runs.ListForEmployeeAsync(token, w.CompanyA, w.EmployeeA)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _loans.ListAsync(token, w.CompanyA)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _config.ListHolidaysAsync(token, w.CompanyA, 2026)).ErrorCode);
        }
        Assert.False(_authz.CanAccessModule("ADMIN", "PayrollConfig"));
        Assert.True(_authz.CanAccessModule("SUPERVISOR", "PayrollConfig"));
    }
}
