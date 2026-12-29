using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Tests;

/// <summary>How company rules apply to one person: settings, two companies, cash bonds, and tax on the second cutoff.</summary>
public sealed class EmployeeDeductionTests : PayrollTestBase
{
    private const string Rate = DeductionModes.CompanyRate;
    private const string Custom = DeductionModes.Custom;
    private const string Off = DeductionModes.NotEnrolled;

    private static readonly PayrollPeriod FirstHalf = new(new(2026, 12, 1), new(2026, 12, 15), new(2026, 12, 15), 1);

    private async Task<PayrollSheet> SheetAsync(string token, long companyId, DateOnly? start = null)
    {
        var result = await _runs.GetAsync(token, companyId, start);
        Ok(result);
        return result.Data!;
    }

    private async Task<Dictionary<string, DeductionSettingDto>> SettingsAsync(string token, long companyId, long employeeId)
    {
        var result = await _deductions.GetAsync(token, companyId, employeeId);
        Ok(result);
        Assert.Equal(DeductionTypes.All, result.Data!.Select(s => s.Type));
        return result.Data!.ToDictionary(s => s.Type);
    }

    /// <summary>Saves what is on the screen with some rows changed.</summary>
    private async Task<ServiceResult<IReadOnlyList<DeductionSettingDto>>> SaveAsync(
        string token, long companyId, long employeeId, params (string Type, string? Mode, decimal? Amount)[] changes)
    {
        var shown = await SettingsAsync(token, companyId, employeeId);
        _clock.Now = _clock.Now.AddSeconds(1);
        return await _deductions.SaveAsync(token, companyId, employeeId, shown.Values.Select(s =>
        {
            int i = Array.FindIndex(changes, c => c.Type == s.Type);
            return i < 0
                ? new DeductionSettingInput(s.Type, s.Mode, s.CustomAmount, s.UpdatedAt)
                : new DeductionSettingInput(s.Type, changes[i].Mode, changes[i].Amount, s.UpdatedAt);
        }).ToList());
    }

    private async Task<string> ModesAsync(long companyId, long employeeId)
    {
        await using var db = NewDb();
        var rows = await db.EmployeeDeductionSettings.Where(s => s.CompanyId == companyId && s.EmployeeId == employeeId).ToListAsync();
        return string.Join(" ", DeductionTypes.All
            .Select(t => rows.SingleOrDefault(r => r.DeductionType == t))
            .Select(r => r is null ? "-" : r.Mode switch { Rate => "rate", Off => "off", _ => $"{r.CustomAmount:0}" }));
    }

    private async Task RemoveSettingsAsync(long employeeId)
    {
        await using var db = NewDb();
        await db.EmployeeDeductionSettings.Where(s => s.EmployeeId == employeeId).ExecuteDeleteAsync();
    }

    private async Task<long> AddBondAsync(World w, decimal target = 1000m, decimal perPayroll = 600m)
    {
        Ok(await _loans.CreateAsync(w.SupA, w.CompanyA, new CreateLoanRequest(w.EmployeeA, PayrollItemCodes.CashBond, "Cash bond", target, perPayroll, false)));
        return (await _loans.ListAsync(w.SupA, w.CompanyA, w.EmployeeA)).Data!.First(l => l.IsBond).DeductionId;
    }

    private async Task SetRateAsync(long employeeId, decimal dailyRate)
    {
        await using var db = NewDb();
        await db.EmployeeSalaries.Where(s => s.EmployeeId == employeeId).ExecuteUpdateAsync(s => s.SetProperty(x => x.BasicSalary, dailyRate));
    }

    // ---- What one setting does to pay ----

    [Fact]
    public async Task NewEmployee_FollowsTheCompanyRates()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        Assert.All((await SettingsAsync(w.SupA, w.CompanyA, w.EmployeeA)).Values, s => Assert.Equal((Rate, null), (s.Mode, s.CustomAmount)));

        PayrollResult pay = Assert.Single((await SheetAsync(w.SupA, w.CompanyA)).Rows).Pay;
        Assert.Equal((550m, 275m, 100m), (pay.Sss, pay.PhilHealth, pay.PagIbig));
        Assert.Equal(1100m + 275m + 100m, pay.EmployerContributions);
    }

    [Fact]
    public void CustomAmount_ReplacesOnlyTheEmployeeShare_AndBothCutoffsAddUp()
    {
        PayrollRules second = Rules() with { DeductionSettings = Settings((DeductionTypes.Sss, new(Custom, 1000.01m))) };
        PayrollRules first = second with { Period = FirstHalf };
        PayrollResult a = PayrollCalculator.Compute(Employee(1000m), [Day(1)], first);
        PayrollResult b = PayrollCalculator.Compute(Employee(1000m), [Day(16)], second);
        PayrollResult standard = PayrollCalculator.Compute(Employee(1000m), [Day(16)], Rules());

        Assert.Equal(1000.01m, a.Sss + b.Sss);
        Assert.Equal(standard.EmployerContributions, b.EmployerContributions);
        Assert.Equal(standard.PhilHealth, b.PhilHealth);
    }

    [Fact]
    public void NotEnrolled_RemovesBothShares_AndNoPayRemovesEverything()
    {
        PayrollResult off = PayrollCalculator.Compute(
            Employee(1000m), [Day(16)], Rules() with { DeductionSettings = Settings((DeductionTypes.Sss, new(Off))) });
        Assert.DoesNotContain(off.Lines, l => l.Code is PayrollItemCodes.SssEmployee or PayrollItemCodes.SssEmployer);
        Assert.Equal(275m, off.PhilHealth);

        PayrollResult unpaid = PayrollCalculator.Compute(
            Employee(1000m), [], Rules() with { DeductionSettings = Settings((DeductionTypes.Tax, new(Custom, 500m))) });
        Assert.Equal((0m, 0m, 0m), (unpaid.TotalDeductions, unpaid.EmployerContributions, unpaid.NetPay));
    }

    [Theory]
    [InlineData(Rate, null, 1284.10)] // 18,400 taxable: 937.50 + 20% of 1,733
    [InlineData(Custom, 900, 450)]
    [InlineData(Off, null, 0)]
    public void Tax_FollowsItsMode(string mode, int? amount, double expected)
    {
        PayrollRules rules = Rules() with
        {
            Settings = new SettingsSnapshot(new Dictionary<string, decimal> { [PayrollSettingCatalog.WorkingDaysPerMonth] = 20m }),
            DeductionSettings = Settings((DeductionTypes.Tax, new(mode, amount)))
        };
        PayrollResult pay = PayrollCalculator.Compute(Employee(2000m), Enumerable.Range(16, 10).Select(d => Day(d)), rules);
        Assert.Equal(18400m, pay.TaxableIncome);
        Assert.Equal((decimal)expected, pay.Tax);
    }

    // ---- Saving settings ----

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    [InlineData(-5.0)]
    [InlineData(0.005)]
    [InlineData(10_000_000.01)]
    public async Task CustomAmount_OutsideTheLimits_IsRefusedAndNothingIsSaved(double? amount)
    {
        World w = await SeedAsync();
        var result = await SaveAsync(w.SupA, w.CompanyA, w.EmployeeA, (DeductionTypes.Sss, Custom, (decimal?)amount));
        Assert.Equal(ServiceErrorCode.ValidationError, result.ErrorCode);
        Assert.Contains("SSS", result.Message);
        Assert.Equal("rate rate rate rate", await ModesAsync(w.CompanyA, w.EmployeeA));
    }

    [Fact]
    public async Task Save_IsUsedByPayroll_Audited_AndRefusedWhenSomeoneElseChangedItFirst()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        var stale = (await SettingsAsync(w.SupA, w.CompanyA, w.EmployeeA)).Values
            .Select(s => new DeductionSettingInput(s.Type, Off, null, s.UpdatedAt)).ToList();
        var saved = await SaveAsync(w.SupA, w.CompanyA, w.EmployeeA, (DeductionTypes.PagIbig, Custom, 0.01m), (DeductionTypes.Sss, Custom, 10_000_000m));
        Ok(saved);
        Assert.Equal(ServiceErrorCode.Conflict, (await _deductions.SaveAsync(w.SupA, w.CompanyA, w.EmployeeA, stale)).ErrorCode);
        Ok(await SaveAsync(w.SupA, w.CompanyA, w.EmployeeA, (DeductionTypes.PagIbig, Rate, 77m), (DeductionTypes.Sss, Custom, 700m)));
        Assert.Equal("700 rate rate rate", await ModesAsync(w.CompanyA, w.EmployeeA));
        Assert.Equal(350m, Assert.Single((await SheetAsync(w.SupA, w.CompanyA)).Rows).Pay.Sss);

        await using var db = NewDb();
        AuditLogEntity audit = await db.AuditLogs.Where(a => a.TableName == "employee_deduction_settings").OrderByDescending(a => a.AuditId).FirstAsync();
        Assert.Equal((w.CompanyA, "UPDATE"), (audit.CompanyId!.Value, audit.Action));
        Assert.Contains("10000000", audit.OldValues);
        Assert.Contains("700", audit.NewValues);
        Assert.Contains("EMP-A", audit.NewValues);
        Assert.DoesNotContain("philhealth", audit.NewValues);
    }

    [Fact]
    public async Task OnlyTheCompanysSupervisor_CanReadOrChangeSettingsAndBonds()
    {
        World w = await SeedAsync();
        long bond = await AddBondAsync(w);
        foreach (string token in new[] { w.Admin, w.SupB })
        {
            Assert.Equal(ServiceErrorCode.Forbidden, (await _deductions.GetAsync(token, w.CompanyA, w.EmployeeA)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _deductions.SaveAsync(token, w.CompanyA, w.EmployeeA, [])).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _loans.ReturnBondAsync(token, w.CompanyA, bond, CutoffStart, null)).ErrorCode);
        }
        Assert.Equal(ServiceErrorCode.NotFound, (await _deductions.GetAsync(w.SupB, w.CompanyB, w.EmployeeA)).ErrorCode);
        Assert.Equal(ServiceErrorCode.NotFound, (await _loans.ReturnBondAsync(w.SupB, w.CompanyB, bond, CutoffStart, null)).ErrorCode);
        Assert.Equal(ServiceErrorCode.NotFound, (await _loans.SetStatusAsync(w.SupB, w.CompanyB, bond, "CANCELLED")).ErrorCode);
    }

    [Fact]
    public async Task MissingSettings_StopApproval_AndAreNotTakenAsZero()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        await RemoveSettingsAsync(w.EmployeeA);
        Assert.Contains("no deduction setting saved for SSS, PhilHealth, Pag-IBIG, Withholding tax", Assert.Single((await SheetAsync(w.SupA, w.CompanyA)).Rows).Problem);
        var refused = await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart);
        Assert.Equal(ServiceErrorCode.ValidationError, refused.ErrorCode);
        Assert.Contains("Ana", refused.Message);

        // Someone nobody chose for yet starts blank, and can be set.
        Assert.All((await SettingsAsync(w.SupA, w.CompanyA, w.EmployeeA)).Values, s => Assert.Null(s.Mode));
        Assert.False((await SaveAsync(w.SupA, w.CompanyA, w.EmployeeA, (DeductionTypes.Sss, Rate, null))).IsSuccess);
        Ok(await SaveAsync(w.SupA, w.CompanyA, w.EmployeeA,
            (DeductionTypes.Sss, Rate, null), (DeductionTypes.PhilHealth, Off, null), (DeductionTypes.PagIbig, Rate, null), (DeductionTypes.Tax, Rate, null)));
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
    }

    // ---- Two companies ----

    [Fact]
    public async Task Contribution_IsActiveInOneCompanyOnly_AndTheOtherIsNotNamed()
    {
        World w = await SeedAsync();
        var both = await _employees.ReassignCompanyAsync(w.Admin, w.EmployeeA, [w.CompanyA, w.CompanyB]);
        Ok(both);
        Assert.Null(both.Data!.DeductionNotice);
        Assert.Equal("off off off rate", await ModesAsync(w.CompanyB, w.EmployeeA));

        var refused = await SaveAsync(w.SupB, w.CompanyB, w.EmployeeA, (DeductionTypes.Sss, Rate, null));
        Assert.Equal(ServiceErrorCode.ValidationError, refused.ErrorCode);
        Assert.Contains("already deducted by another company", refused.Message);
        Assert.DoesNotContain("Company A", refused.Message);
        Ok(await SaveAsync(w.SupB, w.CompanyB, w.EmployeeA, (DeductionTypes.Tax, Off, null)));

        Ok(await SaveAsync(w.SupA, w.CompanyA, w.EmployeeA, (DeductionTypes.Sss, Off, null)));
        Ok(await SaveAsync(w.SupB, w.CompanyB, w.EmployeeA, (DeductionTypes.Sss, Custom, 300m)));
        Assert.Equal("off rate rate rate", await ModesAsync(w.CompanyA, w.EmployeeA));
    }

    [Fact]
    public async Task AlreadyInTwoCompanies_KeepsBoth_ShowsANote_AndOtherSettingsCanStillChange()
    {
        World w = await SeedAsync();
        Ok(await _employees.ReassignCompanyAsync(w.Admin, w.EmployeeA, [w.CompanyA, w.CompanyB]));
        await using (var db = NewDb())
        {
            await db.EmployeeDeductionSettings
                .Where(s => s.EmployeeId == w.EmployeeA && s.CompanyId == w.CompanyB && s.DeductionType == DeductionTypes.Sss)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Mode, Rate));
        }
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        PayrollRow row = Assert.Single((await SheetAsync(w.SupA, w.CompanyA)).Rows);
        Assert.Contains("SSS also deducted by another company", row.Note);
        Assert.Null(row.Problem);
        Ok(await SaveAsync(w.SupB, w.CompanyB, w.EmployeeA, (DeductionTypes.Sss, Custom, 200m), (DeductionTypes.Tax, Off, null)));
        Ok(await _employees.ReassignCompanyAsync(w.Admin, w.EmployeeA, [w.CompanyA, w.CompanyB]));
        Assert.Equal("200 off off off", await ModesAsync(w.CompanyB, w.EmployeeA));
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
    }

    [Fact]
    public async Task MovingToAnotherCompany_KeepsEverySetting_AndComingBackDoesNotEnrollTwice()
    {
        World w = await SeedAsync();
        Ok(await SaveAsync(w.SupA, w.CompanyA, w.EmployeeA,
            (DeductionTypes.Sss, Custom, 700m), (DeductionTypes.PagIbig, Off, null), (DeductionTypes.Tax, Custom, 400m)));
        var moved = await _employees.ReassignCompanyAsync(w.Admin, w.EmployeeA, w.CompanyB);
        Ok(moved);
        Assert.Equal("SSS, PhilHealth: now deducted by Company B.", moved.Data!.DeductionNotice);
        Assert.Equal("700 rate off 400", await ModesAsync(w.CompanyB, w.EmployeeA));
        Assert.Equal("off off off 400", await ModesAsync(w.CompanyA, w.EmployeeA));

        Ok(await _employees.ReassignCompanyAsync(w.Admin, w.EmployeeA, [w.CompanyA, w.CompanyB]));
        Assert.Equal("off off off 400", await ModesAsync(w.CompanyA, w.EmployeeA));
        Assert.Equal("700 rate off 400", await ModesAsync(w.CompanyB, w.EmployeeA));
    }

    [Fact]
    public async Task MovingToTwoNewCompanies_DoesNotChargeACustomTaxTwice()
    {
        World w = await SeedAsync();
        long c = (await _companies.CreateAsync(w.Admin, "Company C")).Data!.CompanyId;
        Ok(await SaveAsync(w.SupA, w.CompanyA, w.EmployeeA, (DeductionTypes.Tax, Custom, 400m)));
        Ok(await _employees.ReassignCompanyAsync(w.Admin, w.EmployeeA, [w.CompanyB, c]));
        Assert.Equal("rate rate rate rate", await ModesAsync(w.CompanyB, w.EmployeeA));
        Assert.Equal("off off off rate", await ModesAsync(c, w.EmployeeA));
    }

    [Fact]
    public async Task ContributionsSplitBetweenCompanies_BothSurviveRemovingOne()
    {
        World w = await SeedAsync();
        Ok(await _employees.ReassignCompanyAsync(w.Admin, w.EmployeeA, [w.CompanyA, w.CompanyB]));
        Ok(await SaveAsync(w.SupA, w.CompanyA, w.EmployeeA, (DeductionTypes.PhilHealth, Off, null)));
        Ok(await SaveAsync(w.SupB, w.CompanyB, w.EmployeeA, (DeductionTypes.PhilHealth, Custom, 250m)));
        Ok(await _employees.ReassignCompanyAsync(w.Admin, w.EmployeeA, w.CompanyB));
        Assert.Equal("rate 250 rate rate", await ModesAsync(w.CompanyB, w.EmployeeA));
        Assert.StartsWith("off off off", await ModesAsync(w.CompanyA, w.EmployeeA));
    }

    [Fact]
    public async Task ClosingACompany_MovesItsContributions_AndReopeningItEnrollsNobodyAgain()
    {
        World w = await SeedAsync();
        Ok(await _employees.ReassignCompanyAsync(w.Admin, w.EmployeeA, [w.CompanyA, w.CompanyB]));
        Ok(await SaveAsync(w.SupA, w.CompanyA, w.EmployeeA, (DeductionTypes.Sss, Custom, 700m)));
        Ok(await _companies.SetActiveAsync(w.Admin, w.CompanyA, false));
        Assert.Equal("700 rate rate rate", await ModesAsync(w.CompanyB, w.EmployeeA));
        Assert.StartsWith("off off off", await ModesAsync(w.CompanyA, w.EmployeeA));
        Ok(await _companies.SetActiveAsync(w.Admin, w.CompanyA, true));
        Assert.StartsWith("off off off", await ModesAsync(w.CompanyA, w.EmployeeA));
        Assert.Equal("700 rate rate rate", await ModesAsync(w.CompanyB, w.EmployeeA));
    }

    [Fact]
    public async Task DeletingACompany_MovesItsContributionsFirst()
    {
        World w = await SeedAsync();
        Ok(await _employees.ReassignCompanyAsync(w.Admin, w.EmployeeA, [w.CompanyA, w.CompanyB]));
        Ok(await _companies.DeleteAsync(w.Admin, w.CompanyA));
        Assert.Equal("rate rate rate rate", await ModesAsync(w.CompanyB, w.EmployeeA));
    }

    [Fact]
    public async Task Loan_IsDeductedAndSeenOnlyByTheCompanyThatOwnsIt()
    {
        World w = await SeedAsync();
        Ok(await _employees.ReassignCompanyAsync(w.Admin, w.EmployeeA, [w.CompanyA, w.CompanyB]));
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        await AddDaysAsync(w.CompanyB, w.EmployeeA, CutoffStart.AddDays(5), 1);
        Ok(await _loans.CreateAsync(w.SupA, w.CompanyA, new CreateLoanRequest(w.EmployeeA, "LOAN", "Salary loan", 1000m, 400m, false)));
        PayrollResult InB(PayrollSheet s) => s.Rows.Single(r => r.Employee.DatabaseId == w.EmployeeA).Pay;
        Assert.Equal(400m, InB(await SheetAsync(w.SupA, w.CompanyA)).Loans);
        Assert.Equal(0m, InB(await SheetAsync(w.SupB, w.CompanyB)).Loans);
        Assert.Empty((await _loans.ListAsync(w.SupB, w.CompanyB)).Data!);

        // After a full move it still belongs to the first company, which the save message says.
        var moved = await _employees.ReassignCompanyAsync(w.Admin, w.EmployeeA, w.CompanyB);
        Assert.Contains("Company A still has ₱1,000.00 left to collect.", moved.Data!.DeductionNotice);
        Assert.Single((await _loans.ListAsync(w.SupA, w.CompanyA)).Data!);
    }

    // ---- Cash bond ----

    [Fact]
    public async Task CashBond_StopsAtItsTarget_AndIsReturnedOnceAfterTheEmployeeLeft()
    {
        World w = await SeedAsync();
        long id = await AddBondAsync(w);
        LoanDto bond = Assert.Single((await _loans.ListAsync(w.SupA, w.CompanyA)).Data!);
        Assert.Equal((0m, false), (bond.Held, bond.CanReturn));
        Assert.False((await _loans.ReturnBondAsync(w.SupA, w.CompanyA, id, CutoffStart, null)).IsSuccess);

        DateOnly[] starts = [CutoffStart, new(2027, 1, 1), new(2027, 1, 16)];
        decimal[] deducted = [600m, 400m, 0m];
        string token = w.SupA;
        for (int i = 0; i < starts.Length; i++)
        {
            await AddDaysAsync(w.CompanyA, w.EmployeeA, starts[i], 3);
            _clock.Now = new DateTimeOffset(starts[i].ToDateTime(new TimeOnly(4, 0)), TimeSpan.Zero).AddDays(6);
            token = await LoginAsync("a@mct.local");
            PayrollResult pay = Assert.Single((await SheetAsync(token, w.CompanyA)).Rows).Pay;
            Assert.Equal(deducted[i], pay.OtherLoans);
            Ok(await _runs.ApproveAsync(token, w.CompanyA, starts[i]));
            if (i == 0)
            {
                // Booked in an approved payroll, so it cannot change until that payroll is released or reopened.
                Assert.Contains("approved payroll", (await _loans.ReturnBondAsync(token, w.CompanyA, id, CutoffStart, null)).Message);
                Assert.False((await _loans.SetStatusAsync(token, w.CompanyA, id, "CANCELLED")).IsSuccess);
                Assert.Equal(0m, Assert.Single((await _loans.ListAsync(token, w.CompanyA)).Data!).Held);
            }
            await FillRemainingCutoffDaysAbsentAsync(w.CompanyA, w.EmployeeA, starts[i]);
            Ok(await _runs.ReleaseAsync(token, w.CompanyA, starts[i]));
            if (i == 0)
            {
                Assert.Contains("Record its return", (await _loans.SetStatusAsync(token, w.CompanyA, id, "CANCELLED")).Message);
            }
        }

        bond = Assert.Single((await _loans.ListAsync(token, w.CompanyA)).Data!);
        Assert.Equal(("PAID", 1000m, true), (bond.Status, bond.Held, bond.CanReturn));
        string admin = await LoginAsync("admin@mct.local");
        Assert.Contains("a cash bond of ₱1,000.00 to return", (await _employees.ReassignCompanyAsync(admin, w.EmployeeA, w.CompanyB)).Data!.DeductionNotice);

        DateOnly today = DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
        Assert.False((await _loans.ReturnBondAsync(token, w.CompanyA, id, today.AddDays(1), null)).IsSuccess);
        var returned = await _loans.ReturnBondAsync(token, w.CompanyA, id, today, "  Paid in cash ");
        Ok(returned);
        Assert.Equal(1000m, returned.Data);
        Assert.False((await _loans.ReturnBondAsync(token, w.CompanyA, id, today, null)).IsSuccess);
        bond = Assert.Single((await _loans.ListAsync(token, w.CompanyA)).Data!);
        Assert.Equal(("RETURNED", 0m, 1000m, today), (bond.Status, bond.Held, bond.ReturnedAmount, bond.ReturnedOn));
    }

    // ---- Approval ----

    [Fact]
    public async Task Approval_IsRefusedWhenTheAmountsChangedAfterTheSheetWasOpened()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        PayrollSheet shown = await SheetAsync(w.SupA, w.CompanyA);
        Ok(await SaveAsync(w.SupA, w.CompanyA, w.EmployeeA, (DeductionTypes.Sss, Off, null)));
        Assert.Equal(ServiceErrorCode.Conflict, (await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart, shown: shown)).ErrorCode);
        Assert.Equal(PayrollState.Open, (await SheetAsync(w.SupA, w.CompanyA)).State);

        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart, shown: await SheetAsync(w.SupA, w.CompanyA)));
        PayrollResult saved = Assert.Single((await SheetAsync(w.SupA, w.CompanyA)).Rows).Pay;
        Ok(await SaveAsync(w.SupA, w.CompanyA, w.EmployeeA, (DeductionTypes.Sss, Custom, 999m)));
        Assert.Equal((0m, saved.NetPay), (saved.Sss, Assert.Single((await SheetAsync(w.SupA, w.CompanyA)).Rows).Pay.NetPay));
        Assert.NotNull(saved.TaxableIncome);
    }

    [Fact]
    public async Task EmployeeHiredInTheSecondCutoff_DoesNotBlockTheFirst()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, FirstHalf.Start, 3);
        Ok(await _employees.CreateAsync(w.Admin, new CreateEmployeeRequest(w.CompanyA, "EMP-NEW", "New", null, 1000m)));
        PayrollRow row = (await SheetAsync(w.SupA, w.CompanyA, FirstHalf.Start)).Rows.Single(r => r.Employee.EmployeeId == "EMP-NEW");
        Assert.Equal((0m, 0m, null, true), (row.Pay.TotalDeductions, row.Pay.EmployerContributions, row.Problem, row.HasNoAttendance));
        Assert.Contains("no attendance imported; no pay", row.Note);
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, FirstHalf.Start));
    }

    // ---- Tax on the second cutoff ----

    /// <summary>Tax on the second cutoff from Dec 1. Ana earns 5,000 a day.</summary>
    private async Task<World> SecondCutoffTaxAsync()
    {
        World w = await SeedAsync();
        await SetRateAsync(w.EmployeeA, 5000m);
        Assert.False((await _config.SaveContributionFrequencyAsync(w.SupA, w.CompanyA, PayrollItemCodes.Tax, "FIRST_CUTOFF")).IsSuccess);

        // Saved in the first cutoff, so that it starts this month.
        DateTimeOffset now = _clock.Now;
        _clock.Now = now.AddDays(-17);
        var saved = await _config.SaveContributionFrequencyAsync(w.SupA, w.CompanyA, PayrollItemCodes.Tax, "SECOND_CUTOFF");
        _clock.Now = now;
        Ok(saved);
        Assert.Equal(FirstHalf.Start, saved.Data);
        return w;
    }

    [Fact]
    public async Task SecondCutoffTax_CoversTheWholeMonth_AndKeepsTheOrderOfApproval()
    {
        World w = await SecondCutoffTaxAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, FirstHalf.Start, 2);
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 9);

        // The first cutoff has attendance but is not approved, so the month's tax is not known.
        PayrollRow pending = Assert.Single((await SheetAsync(w.SupA, w.CompanyA)).Rows);
        Assert.Contains("approve the first cutoff first", pending.Problem);
        Assert.Equal((true, 0m), (pending.Pay.IsTaxPending, pending.Pay.Tax));
        Assert.False((await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart, warningsConfirmed: true)).IsSuccess);

        PayrollResult first = Assert.Single((await SheetAsync(w.SupA, w.CompanyA, FirstHalf.Start)).Rows).Pay;
        Assert.Equal(0m, first.Tax);
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, FirstHalf.Start));
        PayrollResult second = Assert.Single((await SheetAsync(w.SupA, w.CompanyA)).Rows).Pay;
        decimal average = (first.TaxableIncome!.Value + second.TaxableIncome!.Value) / 2m;
        Assert.True(first.TaxableIncome < average && average > 16667m);
        Assert.Equal(2m * Math.Round(937.50m + 0.20m * (average - 16667m), 2, MidpointRounding.AwayFromZero), second.Tax);

        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        var reopen = await _runs.ReopenAsync(w.SupA, w.CompanyA, FirstHalf.Start);
        Assert.False(reopen.IsSuccess);
        Assert.Contains("cannot be reopened", reopen.Message);
        Ok(await _runs.ReopenAsync(w.SupA, w.CompanyA, CutoffStart));
        Ok(await _runs.ReopenAsync(w.SupA, w.CompanyA, FirstHalf.Start));
    }

    [Fact]
    public async Task AttendanceChange_CannotReopenAFirstCutoffWhoseTaxWasTakenOnTheSecond()
    {
        World w = await SecondCutoffTaxAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, FirstHalf.Start, 2);
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 2);
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, FirstHalf.Start));
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        AdjustAttendanceRequest Change(DateOnly date) => new(
            "EMP-A", date, new(8, 0), new(12, 0), new(13, 0), new(17, 0), "Fixed", ConfirmReopenApproved: true);

        var refused = await _attendance.AdjustDailyAttendanceAsync(w.SupA, w.CompanyA, Change(FirstHalf.Start));
        Assert.Equal(ServiceErrorCode.Conflict, refused.ErrorCode);
        Assert.Contains("cannot be reopened", refused.Message);
        Assert.Equal(PayrollState.Approved, (await SheetAsync(w.SupA, w.CompanyA, FirstHalf.Start)).State);

        // The second cutoff first, then the first one.
        Ok(await _attendance.AdjustDailyAttendanceAsync(w.SupA, w.CompanyA, Change(CutoffStart)));
        Ok(await _attendance.AdjustDailyAttendanceAsync(w.SupA, w.CompanyA, Change(FirstHalf.Start)));
        Assert.Equal(PayrollState.Open, (await SheetAsync(w.SupA, w.CompanyA, FirstHalf.Start)).State);
    }

    [Fact]
    public async Task SecondCutoffTax_WithNoFirstCutoff_NeedsAConfirmation_AndThenBlocksTheFirst()
    {
        World w = await SecondCutoffTaxAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 9);
        PayrollSheet sheet = await SheetAsync(w.SupA, w.CompanyA);
        Assert.Equal("NO_FIRST_CUTOFF", Assert.Single(sheet.Warnings).Code);
        Assert.False(sheet.Rows[0].Pay.IsTaxPending);
        var unconfirmed = await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart);
        Assert.Equal(ServiceErrorCode.ValidationError, unconfirmed.ErrorCode);
        Assert.Contains("no attendance or payroll", unconfirmed.Message);
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart, warningsConfirmed: true, shown: sheet));

        await AddDaysAsync(w.CompanyA, w.EmployeeA, FirstHalf.Start, 2);
        Assert.Contains("Reopen that payroll first", (await _runs.ApproveAsync(w.SupA, w.CompanyA, FirstHalf.Start, true)).Message);
        await FillRemainingCutoffDaysAbsentAsync(w.CompanyA, w.EmployeeA, CutoffStart);
        Ok(await _runs.ReleaseAsync(w.SupA, w.CompanyA, CutoffStart));
        Assert.Equal("SECOND_CUTOFF_RELEASED", Assert.Single((await SheetAsync(w.SupA, w.CompanyA, FirstHalf.Start)).Warnings).Code);
        Assert.False((await _runs.ApproveAsync(w.SupA, w.CompanyA, FirstHalf.Start)).IsSuccess);
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, FirstHalf.Start, true));
    }

    [Theory]
    [InlineData(Rate, null)]
    [InlineData(Custom, 900)]
    [InlineData(Off, null)]
    public async Task SomeoneWhoLeftAfterTheFirstCutoff_IsListedWithTheTaxThatIsNotCollected(string mode, int? amount)
    {
        World w = await SecondCutoffTaxAsync();
        long other = (await _employees.CreateAsync(w.Admin, new CreateEmployeeRequest(w.CompanyA, "EMP-C", "Cora", null, 1000m))).Data!.EmployeeId;
        await AddDaysAsync(w.CompanyA, w.EmployeeA, FirstHalf.Start, 9);
        await AddDaysAsync(w.CompanyA, other, CutoffStart, 3);
        Ok(await SaveAsync(w.SupA, w.CompanyA, w.EmployeeA, (DeductionTypes.Tax, mode, amount)));
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, FirstHalf.Start));
        decimal taxable = (await SheetAsync(w.SupA, w.CompanyA, FirstHalf.Start)).Rows.Single(r => r.Employee.EmployeeId == "EMP-A").Pay.TaxableIncome!.Value;
        await using (var db = NewDb())
        {
            await db.Employees.Where(e => e.EmployeeId == w.EmployeeA).ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, "RESIGNED"));
        }

        PayrollSheet sheet = await SheetAsync(w.SupA, w.CompanyA);
        if (mode == Off)
        {
            Assert.Empty(sheet.Warnings);
            Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
            return;
        }
        PayrollWarning warning = Assert.Single(sheet.Warnings);
        Assert.Equal(("UNCOLLECTED_TAX", "EMP-A"), (warning.Code, warning.EmployeeCode));
        Assert.Equal(amount ?? 2m * PayrollCalculator.ComputeTax(taxable / 2m, Brackets()), warning.Amount);
        Assert.False((await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart)).IsSuccess);
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart, true));
        await using var check = NewDb();
        Assert.Contains("UNCOLLECTED_TAX", (await check.AuditLogs.OrderByDescending(a => a.AuditId).FirstAsync(a => a.Action == "APPROVE")).NewValues);
    }

    // ---- Rates, tax table, and schedules ----

    [Theory]
    [InlineData(0, 0, 0)]              // no salary
    [InlineData(4999.99, 0, 0)]        // below the first row
    [InlineData(5000, 250, 500)]       // a row starts at its own salary
    [InlineData(21999.99, 250, 500)]
    [InlineData(22000, 1100, 2200)]    // 5% and 10%
    [InlineData(22000.10, 1100.01, 2200.01)] // 1,100.005 rounds up
    public void ContributionRow_IsTheHighestOneTheSalaryReaches(decimal salary, decimal employee, decimal employer)
    {
        ContributionRateEntity[] rates =
        [
            new() { ContributionType = "SSS", RateType = "PERCENT", SalaryFrom = 22000m, EmployeeShare = 0.05m, EmployerShare = 0.10m },
            new() { ContributionType = "SSS", RateType = "FIXED", SalaryFrom = 5000m, EmployeeShare = 250m, EmployerShare = 500m },
            new() { ContributionType = "PAGIBIG", RateType = "FIXED", SalaryFrom = 0m, EmployeeShare = 9999m, EmployerShare = 9999m }
        ];
        Assert.Equal((employee, employer), PayrollCalculator.MonthlyContribution(DeductionTypes.Sss, salary, rates));
    }

    [Fact]
    public void CompanyRate_SplitsBothSharesSoTheMonthIsExact()
    {
        // 1,000.37 a day is 22,008.14 a month, which gives shares with an odd centavo.
        PayrollResult a = PayrollCalculator.Compute(Employee(1000.37m), [Day(1)], Rules() with { Period = FirstHalf });
        PayrollResult b = PayrollCalculator.Compute(Employee(1000.37m), [Day(16)], Rules());
        decimal Month(string code) => a.Lines.Concat(b.Lines).Where(l => l.Code == code).Sum(l => l.Amount);

        Assert.Equal((550.21m, 550.20m), (a.Sss, b.Sss));
        Assert.Equal((1100.41m, 2200.81m), (Month(PayrollItemCodes.SssEmployee), Month(PayrollItemCodes.SssEmployer)));
        Assert.Equal((550.20m, 550.20m), (Month(PayrollItemCodes.PhilHealthEmployee), Month(PayrollItemCodes.PhilHealthEmployer)));
        Assert.Equal((200m, 200m), (Month(PayrollItemCodes.PagIbigEmployee), Month(PayrollItemCodes.PagIbigEmployer)));
    }

    [Theory]
    [InlineData(PayrollItemCodes.SssEmployee, PayrollItemCodes.SssEmployer, 1100, 2200)]
    [InlineData(PayrollItemCodes.PhilHealthEmployee, PayrollItemCodes.PhilHealthEmployer, 550, 550)]
    [InlineData(PayrollItemCodes.PagIbigEmployee, PayrollItemCodes.PagIbigEmployer, 200, 200)]
    public void ContributionOnTheSecondCutoff_TakesTheWholeMonthThere_AndNothingInTheFirst(
        string code, string employerCode, decimal employee, decimal employer)
    {
        PayrollRules second = Rules() with { ContributionFrequencies = new Dictionary<string, string> { [code] = "SECOND_CUTOFF" } };
        PayrollResult a = PayrollCalculator.Compute(Employee(1000m), [Day(1)], second with { Period = FirstHalf });
        PayrollResult b = PayrollCalculator.Compute(Employee(1000m), [Day(16)], second);

        Assert.DoesNotContain(a.Lines, l => l.Code == code || l.Code == employerCode);
        Assert.Equal((employee, employer), (b.Lines.Single(l => l.Code == code).Amount, b.Lines.Single(l => l.Code == employerCode).Amount));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(10416.99, 0)]
    [InlineData(10417, 0)]
    [InlineData(10417.10, 0.02)] // 0.015 rounds up
    [InlineData(16666.99, 937.50)]
    [InlineData(16667, 937.50)]
    [InlineData(20000, 1604.10)] // 937.50 + 20% of 3,333
    public void TaxTable_UsesTheRowTheTaxablePayReaches(decimal taxable, decimal expected) =>
        Assert.Equal(expected, PayrollCalculator.ComputeTax(taxable, Brackets()));

    [Fact]
    public void CustomTaxOnTheSecondCutoff_IsTheWholeAmountOnce()
    {
        PayrollRules rules = Rules() with
        {
            ContributionFrequencies = new Dictionary<string, string> { [PayrollItemCodes.Tax] = "SECOND_CUTOFF" },
            DeductionSettings = Settings((DeductionTypes.Tax, new(Custom, 900m)))
        };
        Assert.Equal(0m, PayrollCalculator.Compute(Employee(1000m), [Day(1)], rules with { Period = FirstHalf }).Tax);
        Assert.Equal(900m, PayrollCalculator.Compute(Employee(1000m), [Day(16)], rules).Tax);
    }

    [Fact]
    public void ContributionsAbovePay_LeaveNothingToTax()
    {
        PayrollResult pay = PayrollCalculator.Compute(Employee(1000m), [Day(16, worked: 0.5m)], Rules());
        Assert.Equal((0m, 0m, 500m - 925m), (pay.TaxableIncome, pay.Tax, pay.NetPay));
    }

    // ---- Company deductions ----

    [Fact]
    public void PercentDeduction_FollowsBasicPay_AndIsTakenAfterTax()
    {
        CompanyItemRule meals = new("C1", "Meals", false, "EVERY_PERIOD", "PERCENT_BASIC", 0.02m, "ALL", true, new HashSet<long>());
        // The overtime shows that only basic pay counts.
        AttendanceRecord[] days = [Day(16), Day(17, overtime: 120), Day(18, worked: 0.5m)];
        PayrollResult without = PayrollCalculator.Compute(Employee(1000m), days, Rules());
        PayrollResult with = PayrollCalculator.Compute(Employee(1000m), days, Rules(meals));

        Assert.Equal((50m, without.NetPay - 50m), (with.CompanyDeductions, with.NetPay));
        Assert.Equal((without.TaxableIncome, without.Tax), (with.TaxableIncome, with.Tax));
    }

    [Theory]
    [InlineData("EVERY_PERIOD", "ALL", 0, 150, 150)]
    [InlineData("FIRST_CUTOFF", "ALL", 0, 150, 0)]
    [InlineData("SECOND_CUTOFF", "ALL", 0, 0, 150)]
    [InlineData("EVERY_PERIOD", "SELECTED", 1, 150, 150)]
    [InlineData("EVERY_PERIOD", "SELECTED", 2, 0, 0)] // someone else was chosen
    public void FixedDeduction_IsTakenOnlyOnItsScheduleAndFromTheChosenPeople(
        string frequency, string eligibility, long chosen, decimal first, decimal second)
    {
        PayrollRules rules = Rules(new CompanyItemRule("C1", "Uniform", false, frequency, "FIXED", 150m, eligibility, true, new HashSet<long> { chosen }));
        Assert.Equal((first, second), (
            PayrollCalculator.Compute(Employee(1000m), [Day(1)], rules with { Period = FirstHalf }).CompanyDeductions,
            PayrollCalculator.Compute(Employee(1000m), [Day(16)], rules).CompanyDeductions));
    }

    // ---- Loans, cash advances, and other deductions ----

    private async Task<LoanDto> AddLoanAsync(World w, string code, string description, decimal total, decimal installment, bool nextCutoff = false)
    {
        Ok(await _loans.CreateAsync(w.SupA, w.CompanyA, new CreateLoanRequest(w.EmployeeA, code, description, total, installment, nextCutoff)));
        return (await _loans.ListAsync(w.SupA, w.CompanyA)).Data![0];
    }

    private async Task<PayrollResult> PayAsync(World w, DateOnly? start = null) =>
        Assert.Single((await SheetAsync(w.SupA, w.CompanyA, start)).Rows).Pay;

    [Theory]
    [InlineData(PayrollItemCodes.Loan)]
    [InlineData(PayrollItemCodes.CashAdvance)]
    [InlineData(PayrollItemCodes.OtherDeduction)]
    public async Task EachKind_IsCollectedUnderItsOwnTotalAndName_AndDoesNotLowerTax(string code)
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        PayrollResult before = await PayAsync(w);
        LoanDto added = await AddLoanAsync(w, code, "  Broken phone ", 500m, 200m);
        Assert.Equal(("Broken phone", 500m, 200m, CutoffStart, "ACTIVE", code),
            (added.Description, added.Balance, added.Installment, added.StartsOn, added.Status, added.ItemCode));

        PayrollResult pay = await PayAsync(w);
        decimal Expected(string kind) => kind == code ? 200m : 0m;
        Assert.Equal((Expected(PayrollItemCodes.Loan), Expected(PayrollItemCodes.CashAdvance), Expected(PayrollItemCodes.OtherDeduction)),
            (pay.Loans, pay.CashAdvances, pay.OtherLoans));
        Assert.Equal("Broken phone", pay.Lines.Single(l => l.DeductionId == added.DeductionId).Label);
        Assert.Equal((before.TaxableIncome, before.NetPay - 200m), (pay.TaxableIncome, pay.NetPay));

        await FillRemainingCutoffDaysAbsentAsync(w.CompanyA, w.EmployeeA, CutoffStart);
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        Ok(await _runs.ReleaseAsync(w.SupA, w.CompanyA, CutoffStart));
        LoanDto left = Assert.Single((await _loans.ListAsync(w.SupA, w.CompanyA)).Data!);
        Assert.Equal((300m, 200m, "ACTIVE"), (left.Balance, left.Held, left.Status));
    }

    [Fact]
    public async Task PausedLoan_IsSkippedUntilResumed_AndCancelledOneCannotComeBack()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        await AddLoanAsync(w, PayrollItemCodes.CashAdvance, "Advance", 300m, 300m);
        long id = (await AddLoanAsync(w, PayrollItemCodes.Loan, "Salary loan", 1000m, 400m)).DeductionId;

        Ok(await _loans.SetStatusAsync(w.SupA, w.CompanyA, id, "SUSPENDED"));
        PayrollResult paused = await PayAsync(w);
        Assert.Equal((0m, 300m), (paused.Loans, paused.CashAdvances));
        Ok(await _loans.SetStatusAsync(w.SupA, w.CompanyA, id, "ACTIVE"));
        Assert.Equal(400m, (await PayAsync(w)).Loans);

        Assert.Equal(ServiceErrorCode.ValidationError, (await _loans.SetStatusAsync(w.SupA, w.CompanyA, id, "PAID")).ErrorCode);
        Ok(await _loans.SetStatusAsync(w.SupA, w.CompanyA, id, "CANCELLED"));
        Assert.Equal(0m, (await PayAsync(w)).Loans);
        Assert.Equal(ServiceErrorCode.ValidationError, (await _loans.SetStatusAsync(w.SupA, w.CompanyA, id, "ACTIVE")).ErrorCode);

        await using var db = NewDb();
        var audits = await db.AuditLogs.Where(a => a.TableName == "employee_deductions" && a.RecordId == id).OrderBy(a => a.AuditId).ToListAsync();
        Assert.Equal(["CREATE", "UPDATE", "UPDATE", "UPDATE"], audits.Select(a => a.Action));
        Assert.Contains("ACTIVE", audits[^1].OldValues);
        Assert.Contains("CANCELLED", audits[^1].NewValues);
    }

    [Fact]
    public async Task LoanStartingNextCutoff_LeavesThisOneAlone_AndCannotStartInAnApprovedOne()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        await AddDaysAsync(w.CompanyA, w.EmployeeA, NextMonth, 3);
        Assert.Equal(NextMonth, (await AddLoanAsync(w, PayrollItemCodes.Loan, "Salary loan", 1000m, 400m, nextCutoff: true)).StartsOn);
        Assert.Equal(0m, (await PayAsync(w)).Loans);

        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        var late = await _loans.CreateAsync(w.SupA, w.CompanyA, new CreateLoanRequest(w.EmployeeA, PayrollItemCodes.Loan, "Late", 100m, 100m, false));
        Assert.Equal(ServiceErrorCode.ValidationError, late.ErrorCode);
        Assert.Contains("Start with the next cutoff", late.Message);

        _clock.Now = new DateTimeOffset(2027, 1, 5, 4, 0, 0, TimeSpan.Zero);
        string token = await LoginAsync("a@mct.local");
        Assert.Equal(400m, Assert.Single((await SheetAsync(token, w.CompanyA)).Rows).Pay.Loans);
    }

    [Theory]
    [InlineData(PayrollItemCodes.SssEmployee, 1000, 400, 5)] // not something collected over time
    [InlineData(PayrollItemCodes.Loan, 0, 400, 5)]
    [InlineData(PayrollItemCodes.CashAdvance, -1, -1, 5)]
    [InlineData(PayrollItemCodes.CashAdvance, 1000, 0, 5)]
    [InlineData(PayrollItemCodes.CashAdvance, 1000, 1000.01, 5)]
    [InlineData(PayrollItemCodes.OtherDeduction, 10_000_000.01, 400, 5)]
    [InlineData(PayrollItemCodes.OtherDeduction, 1000, 400, 251)]
    public async Task InvalidLoan_IsRefusedAndNothingIsSaved(string code, decimal total, decimal installment, int descriptionLength)
    {
        World w = await SeedAsync();
        var result = await _loans.CreateAsync(w.SupA, w.CompanyA,
            new CreateLoanRequest(w.EmployeeA, code, new string('d', descriptionLength), total, installment, false));
        Assert.Equal(ServiceErrorCode.ValidationError, result.ErrorCode);
        Assert.Empty((await _loans.ListAsync(w.SupA, w.CompanyA)).Data!);
    }

    [Fact]
    public async Task OnlyTheCompanysSupervisor_CanAddOrChangeLoans()
    {
        World w = await SeedAsync();
        LoanDto loan = await AddLoanAsync(w, PayrollItemCodes.Loan, "Salary loan", 1000m, 400m);
        foreach (string? token in new[] { w.Admin, w.SupB })
        {
            Assert.Equal(ServiceErrorCode.Forbidden, (await _loans.CreateAsync(
                token, w.CompanyA, new CreateLoanRequest(w.EmployeeA, PayrollItemCodes.Loan, "x", 1m, 1m, false))).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _loans.SetStatusAsync(token, w.CompanyA, loan.DeductionId, "CANCELLED")).ErrorCode);
        }
        Assert.False((await _loans.SetStatusAsync("not-a-session", w.CompanyA, loan.DeductionId, "CANCELLED")).IsSuccess);
        Assert.Equal(loan, Assert.Single((await _loans.ListAsync(w.SupA, w.CompanyA)).Data!));
    }

    [Fact]
    public async Task DeductionsAbovePay_StopApprovalUntilTheLoanIsPaused()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 1);
        long id = (await AddLoanAsync(w, PayrollItemCodes.Loan, "Salary loan", 1000m, 400m)).DeductionId;
        Assert.Contains("₱325.00 more than pay", Assert.Single((await SheetAsync(w.SupA, w.CompanyA)).Rows).Problem); // 1,000 - 925 - 400
        Assert.Equal(ServiceErrorCode.ValidationError, (await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart)).ErrorCode);

        Ok(await _loans.SetStatusAsync(w.SupA, w.CompanyA, id, "SUSPENDED"));
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        Assert.Equal(75m, (await PayAsync(w)).NetPay);
    }
}
