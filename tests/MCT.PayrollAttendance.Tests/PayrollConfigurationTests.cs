using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Admin;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Payroll;
using MCT.PayrollAttendance.Utils;

namespace MCT.PayrollAttendance.Tests;

public sealed class PayrollConfigurationTests : PayrollTestBase
{
    private static readonly SettingsSnapshot TwentyDays = new(new Dictionary<string, decimal> { [PayrollSettingCatalog.WorkingDaysPerMonth] = 20m });

    private static SaveItemRequest Uniform(decimal amount = 150m, long? id = null, IReadOnlyList<long>? employees = null) =>
        new(id, "Uniform", false, "EVERY_PERIOD", "FIXED", amount, employees is null ? "ALL" : "SELECTED", true, null, employees ?? []);

    [Fact]
    public async Task CompanyDeduction_IsVisibleAndAppliedOnlyInItsOwnCompany()
    {
        World w = await SeedAsync();
        var saved = await _config.SaveItemAsync(w.SupA, w.CompanyA, Uniform());
        Assert.True(saved.IsSuccess, saved.Message);

        Assert.Equal("Uniform", Assert.Single((await _config.ListItemsAsync(w.SupA, w.CompanyA)).Data!.Items).Name);
        Assert.Empty((await _config.ListItemsAsync(w.SupB, w.CompanyB)).Data!.Items);
        Assert.Empty((await _config.GetHistoryAsync(w.SupB, w.CompanyB)).Data!);

        // Company B can neither open Company A nor touch its category by ID, and may reuse the name.
        Assert.Equal(ServiceErrorCode.Forbidden, (await _config.ListItemsAsync(w.SupB, w.CompanyA)).ErrorCode);
        Assert.Equal(ServiceErrorCode.NotFound, (await _config.SaveItemAsync(w.SupB, w.CompanyB, Uniform(1m, saved.Data!.ItemTypeId))).ErrorCode);
        Assert.Equal(ServiceErrorCode.NotFound, (await _config.StopItemAsync(w.SupB, w.CompanyB, saved.Data!.ItemTypeId)).ErrorCode);

        PayrollRun runA = (await _payroll.LoadRunAsync(w.SupA, w.CompanyA)).Data!;
        PayrollRun runB = (await _payroll.LoadRunAsync(w.SupB, w.CompanyB)).Data!;
        Assert.Equal(150m, runA.Compute(Assert.Single(runA.Employees), runA.Periods[0]).CompanyDeductions);
        Assert.Equal(0m, runB.Compute(Assert.Single(runB.Employees), runB.Periods[0]).CompanyDeductions);

        Assert.True((await _config.SaveItemAsync(w.SupB, w.CompanyB, Uniform(99m))).IsSuccess);
        Assert.Equal(ServiceErrorCode.Conflict, (await _config.SaveItemAsync(w.SupA, w.CompanyA, Uniform())).ErrorCode);
    }

    [Fact]
    public async Task SelectedEligibility_RejectsEmployeesFromAnotherCompany()
    {
        World w = await SeedAsync();
        Assert.False((await _config.SaveItemAsync(w.SupA, w.CompanyA, Uniform(employees: [w.EmployeeB]))).IsSuccess);
        Assert.True((await _config.SaveItemAsync(w.SupA, w.CompanyA, Uniform(employees: [w.EmployeeA]))).IsSuccess);
    }

    [Fact]
    public async Task ItemChange_AppliesFromItsDateAndKeepsEarlierVersion()
    {
        World w = await SeedAsync();
        long id = (await _config.SaveItemAsync(w.SupA, w.CompanyA, Uniform(150m))).Data!.ItemTypeId;
        await ApproveCurrentCutoffAsync(w.SupA, w.CompanyA, w.EmployeeA);
        var changed = await _config.SaveItemAsync(w.SupA, w.CompanyA, Uniform(200m, id));
        Assert.Equal(new ItemSaved(id, NextMonth), changed.Data);
        Assert.False((await _config.SaveItemAsync(w.SupA, w.CompanyA, Uniform(1m, id) with { EffectiveTo = NextMonth.AddDays(-1) })).IsSuccess);

        Assert.Equal(150m, Assert.Single((await RulesAsync(w.SupA, w.CompanyA)).Items).Amount);
        _clock.Now = new DateTimeOffset(2027, 1, 5, 4, 0, 0, TimeSpan.Zero);
        string token = await LoginAsync("a@mct.local");
        var periods = (await _config.GetPayrollRulesAsync(token, w.CompanyA, 2)).Data!;
        Assert.Equal(200m, Assert.Single(periods[0].Items).Amount);
        Assert.Equal(150m, Assert.Single(periods[1].Items).Amount);
    }

    [Fact]
    public async Task StoppedItem_KeepsCurrentCutoff_AndUnstartedItemFreesItsName()
    {
        World w = await SeedAsync();
        long started = (await _config.SaveItemAsync(w.SupA, w.CompanyA, Uniform())).Data!.ItemTypeId;
        Assert.True((await _config.StopItemAsync(w.SupA, w.CompanyA, started)).IsSuccess);
        Assert.Equal(new DateOnly(2026, 12, 31), Assert.Single((await _config.ListItemsAsync(w.SupA, w.CompanyA)).Data!.Items).EffectiveTo);

        await ApproveCurrentCutoffAsync(w.SupB, w.CompanyB, w.EmployeeB);
        long future = (await _config.SaveItemAsync(w.SupB, w.CompanyB, Uniform())).Data!.ItemTypeId;
        Assert.True((await _config.StopItemAsync(w.SupB, w.CompanyB, future)).IsSuccess);
        Assert.True((await _config.SaveItemAsync(w.SupB, w.CompanyB, Uniform())).IsSuccess);
    }

    [Fact]
    public async Task Settings_ArePerCompanyDatedAndValidated()
    {
        World w = await SeedAsync();
        async Task<ServiceResult<IReadOnlyDictionary<string, DateOnly>>> SaveAsync(string token, long company, string key, decimal value) =>
            await _config.SaveSettingsAsync(token, company, SettingSection.Salary, new Dictionary<string, decimal> { [key] = value });
        async Task<SettingDto> DaysAsync() => (await _config.GetSettingsAsync(w.SupA, w.CompanyA)).Data!.Settings
            .Single(s => s.Definition.Key == PayrollSettingCatalog.WorkingDaysPerMonth);

        var saved = await SaveAsync(w.SupA, w.CompanyA, PayrollSettingCatalog.WorkingDaysPerMonth, 26m);
        Assert.Equal(CutoffStart, Assert.Single(saved.Data!).Value);
        Assert.Empty((await SaveAsync(w.SupA, w.CompanyA, PayrollSettingCatalog.WorkingDaysPerMonth, 26m)).Data!);
        Assert.Equal(26m, (await RulesAsync(w.SupA, w.CompanyA)).Settings[PayrollSettingCatalog.WorkingDaysPerMonth]);
        Assert.Equal(22m, (await RulesAsync(w.SupB, w.CompanyB)).Settings[PayrollSettingCatalog.WorkingDaysPerMonth]);

        // The approved cutoff keeps 26. The form shows the value a save would replace, and what applies until then.
        await ApproveCurrentCutoffAsync(w.SupA, w.CompanyA, w.EmployeeA);
        Ok(await SaveAsync(w.SupA, w.CompanyA, PayrollSettingCatalog.WorkingDaysPerMonth, 24m));
        SettingDto setting = await DaysAsync();
        Assert.Equal((24m, NextMonth, 26m, null), (setting.Value, setting.StartsOn, setting.CurrentValue, setting.UpcomingValue));
        Assert.False((await SaveAsync(w.SupA, w.CompanyA, PayrollSettingCatalog.WorkingDaysPerMonth, 0m)).IsSuccess);

        // Once the payroll is open again, a change starts with it and replaces the later one.
        Ok(await _runs.ReopenAsync(w.SupA, w.CompanyA, CutoffStart));
        setting = await DaysAsync();
        Assert.Equal((26m, CutoffStart, 24m, NextMonth), (setting.Value, setting.StartsOn, setting.UpcomingValue, setting.UpcomingFrom));
        Ok(await SaveAsync(w.SupA, w.CompanyA, PayrollSettingCatalog.WorkingDaysPerMonth, 25m));
        setting = await DaysAsync();
        Assert.Equal((25m, null), (setting.Value, setting.UpcomingFrom));
        Assert.Contains((await _config.GetHistoryAsync(w.SupA, w.CompanyA)).Data!, h => h.OldValues!.Contains("replaced_later_changes"));

        Assert.Equal(NextMonth, Assert.Single((await SaveAsync(w.SupA, w.CompanyA, PayrollSettingCatalog.FirstCutoffEndDay, 10m)).Data!).Value);
        Assert.Equal((CutoffStart, new DateOnly(2026, 12, 31)), await PeriodAsync(w.SupA, w.CompanyA));
        _clock.Now = new DateTimeOffset(2027, 1, 12, 4, 0, 0, TimeSpan.Zero);
        PayrollPeriod period = (await RulesAsync(await LoginAsync("a@mct.local"), w.CompanyA)).Period;
        Assert.Equal((new DateOnly(2027, 1, 11), new DateOnly(2027, 1, 31), 2), (period.Start, period.End, period.Cutoff));
        Assert.Equal(period.End, period.PayDate);
    }

    private async Task<(DateOnly, DateOnly)> PeriodAsync(string token, long companyId)
    {
        PayrollPeriod period = (await RulesAsync(token, companyId)).Period;
        return (period.Start, period.End);
    }

    [Fact]
    public async Task Save_IsRefusedWhenThePayrollWasApprovedAfterTheDateWasShown()
    {
        World w = await SeedAsync();
        RuleStarts shown = (await _config.GetSettingsAsync(w.SupA, w.CompanyA)).Data!.Starts;
        Assert.Equal((CutoffStart, NextMonth), (shown.Cutoff, shown.Month));
        await ApproveCurrentCutoffAsync(w.SupA, w.CompanyA, w.EmployeeA);

        Assert.Equal(ServiceErrorCode.StartDateChanged, (await _config.SaveSettingsAsync(w.SupA, w.CompanyA, SettingSection.Salary,
            new Dictionary<string, decimal> { [PayrollSettingCatalog.WorkingDaysPerMonth] = 26m }, shown)).ErrorCode);
        Assert.Equal(ServiceErrorCode.StartDateChanged, (await _config.SaveItemAsync(w.SupA, w.CompanyA, Uniform(), shown.Cutoff)).ErrorCode);
        Assert.Equal(ServiceErrorCode.StartDateChanged,
            (await _config.SaveContributionRatesAsync(w.SupA, w.CompanyA, "SSS", [new(0m, "PERCENT", 0.06m, 0.11m)], shown.Cutoff)).ErrorCode);
        Assert.Equal(ServiceErrorCode.StartDateChanged, (await _config.SaveTaxBracketsAsync(w.SupA, w.CompanyA, [new(0m, 0m, 0m)], shown.Cutoff)).ErrorCode);
        await using var db = NewDb();
        Assert.False(await db.PayrollSettings.AnyAsync(s => s.CompanyId == w.CompanyA));
        Assert.False(await db.PayrollItemTypes.AnyAsync(t => t.CompanyId == w.CompanyA));
        Assert.False(await db.ContributionRates.AnyAsync(r => r.CompanyId == w.CompanyA));

        // The month a schedule would start in did not move, so that save still goes through.
        var frequency = await _config.SaveContributionFrequencyAsync(w.SupA, w.CompanyA, PayrollItemCodes.SssEmployee, "FIRST_CUTOFF", shown.Month);
        Assert.Equal(NextMonth, frequency.Data);
    }

    [Theory]
    // First cutoff, nothing approved: this cutoff and this month.
    [InlineData("2026-12-05", "", "2026-12-01", "2026-12-01")]
    // First cutoff approved: the second one, and the next month.
    [InlineData("2026-12-05", "2026-12-01/2026-12-15", "2026-12-16", "2027-01-01")]
    // Second cutoff: a month is never split in two ways.
    [InlineData("2026-12-20", "", "2026-12-16", "2027-01-01")]
    [InlineData("2026-12-20", "2026-12-16/2026-12-31", "2027-01-01", "2027-01-01")]
    // Approved ahead of time: every approved cutoff is passed.
    [InlineData("2026-12-20", "2026-12-16/2026-12-31,2027-01-01/2027-01-15", "2027-01-16", "2027-02-01")]
    // A later month is approved but the current cutoff is open.
    [InlineData("2026-12-05", "2027-01-01/2027-01-15", "2026-12-01", "2027-02-01")]
    // Approved months in the past change nothing.
    [InlineData("2026-12-05", "2026-11-16/2026-11-30", "2026-12-01", "2026-12-01")]
    public void RuleStarts_SkipApprovedCutoffs(string today, string approved, string cutoff, string month)
    {
        List<(DateOnly, DateOnly)> locked = approved.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(r => r.Split('/')).Select(r => (DateOnly.Parse(r[0]), DateOnly.Parse(r[1]))).ToList();
        RuleStarts starts = RuleStarts.Compute(DateOnly.Parse(today), new SettingHistory([]), locked);
        Assert.Equal((DateOnly.Parse(cutoff), DateOnly.Parse(month)), (starts.Cutoff, starts.Month));
    }

    [Fact]
    public async Task GovernmentRates_AreEditableBySupervisorOnlyAndApplyToTheirCompanyOnly()
    {
        World w = await SeedAsync();
        ContributionRateInput[] rows = [new(0m, "PERCENT", 0.06m, 0.11m)];
        Assert.Equal(ServiceErrorCode.Forbidden, (await _config.SaveContributionRatesAsync(w.Admin, w.CompanyA, "SSS", rows)).ErrorCode);
        Assert.Equal(ServiceErrorCode.Forbidden, (await _config.SaveTaxBracketsAsync(w.Admin, w.CompanyA, [new(0m, 0m, 0m)])).ErrorCode);
        Assert.Equal(ServiceErrorCode.Forbidden, (await _config.GetGovernmentRatesAsync(w.Admin, w.CompanyA)).ErrorCode);
        Assert.Equal(ServiceErrorCode.Forbidden, (await _config.SaveContributionRatesAsync(w.SupA, w.CompanyB, "SSS", rows)).ErrorCode);
        Assert.Equal(ServiceErrorCode.Forbidden, (await _config.SaveTaxBracketsAsync(w.SupA, w.CompanyB, [new(0m, 0m, 0m)])).ErrorCode);
        Assert.Equal(ServiceErrorCode.Forbidden, (await _config.ListItemsAsync(w.Admin, w.CompanyA)).ErrorCode);
        Assert.True((await _config.GetGovernmentRatesAsync(w.SupA, w.CompanyA)).IsSuccess);

        await ApproveCurrentCutoffAsync(w.SupA, w.CompanyA, w.EmployeeA);
        Assert.False((await _config.SaveContributionRatesAsync(w.SupA, w.CompanyA, "SSS", [new(100m, "PERCENT", 0.06m, 0.11m)])).IsSuccess);
        Assert.True((await _config.SaveContributionRatesAsync(w.SupA, w.CompanyA, "SSS", rows)).IsSuccess);
        Assert.Equal(0.05m, (await RulesAsync(w.SupA, w.CompanyA)).ContributionRates.Single(r => r.ContributionType == "SSS").EmployeeShare);
        _clock.Now = new DateTimeOffset(2027, 1, 5, 4, 0, 0, TimeSpan.Zero);
        PayrollRules january = await RulesAsync(await LoginAsync("a@mct.local"), w.CompanyA);
        Assert.Equal(0.06m, january.ContributionRates.Single(r => r.ContributionType == "SSS").EmployeeShare);
        Assert.Equal(3, january.TaxBrackets.Count);

        // Company B keeps the starting rates and cannot see Company A's version or its history.
        string supB = await LoginAsync("b@mct.local");
        Assert.Equal(0.05m, (await RulesAsync(supB, w.CompanyB)).ContributionRates.Single(r => r.ContributionType == "SSS").EmployeeShare);
        Assert.All((await _config.GetGovernmentRatesAsync(supB, w.CompanyB)).Data!.Contributions, v => Assert.True(v.IsDefault));
        Assert.DoesNotContain((await _config.GetHistoryAsync(supB, w.CompanyB)).Data!, h => h.Area == "contribution_rates");
        string supA = await LoginAsync("a@mct.local");
        Assert.Contains((await _config.GetHistoryAsync(supA, w.CompanyA)).Data!, h => h.Area == "contribution_rates" && h.OldValues!.Contains("0.05"));

        // Company B's own SSS and tax tables leave Company A and the starting rows untouched.
        await AddDaysAsync(w.CompanyB, w.EmployeeB, NextMonth, 3);
        await AddDaysAsync(w.CompanyB, w.EmployeeB, new DateOnly(2027, 1, 16), 3);
        Ok(await _runs.ApproveAsync(supB, w.CompanyB, NextMonth));
        Assert.True((await _config.SaveContributionRatesAsync(supB, w.CompanyB, "SSS", [new(0m, "PERCENT", 0.07m, 0.12m)])).IsSuccess);
        Assert.True((await _config.SaveTaxBracketsAsync(supB, w.CompanyB, [new(0m, 0m, 0m), new(12000m, 0m, 0.15m)])).IsSuccess);
        _clock.Now = new DateTimeOffset(2027, 2, 3, 4, 0, 0, TimeSpan.Zero);
        PayrollRules rulesA = await RulesAsync(await LoginAsync("a@mct.local"), w.CompanyA);
        PayrollRules rulesB = await RulesAsync(await LoginAsync("b@mct.local"), w.CompanyB);
        Assert.Equal(0.06m, rulesA.ContributionRates.Single(r => r.ContributionType == "SSS").EmployeeShare);
        Assert.Equal(0.07m, rulesB.ContributionRates.Single(r => r.ContributionType == "SSS").EmployeeShare);
        Assert.Equal(3, rulesA.TaxBrackets.Count);
        Assert.Equal(2, rulesB.TaxBrackets.Count);
        await using var db = NewDb();
        Assert.All(await db.ContributionRates.Where(r => r.CompanyId == null).ToListAsync(), r => Assert.Null(r.EffectiveTo));
        Assert.All(await db.TaxBrackets.Where(b => b.CompanyId == null).ToListAsync(), b => Assert.Null(b.EffectiveTo));
    }

    [Fact]
    public async Task MissingGovernmentRates_BlockPayrollInsteadOfDeductingZero()
    {
        World w = await SeedAsync();
        await using (var db = NewDb())
        {
            await db.ContributionRates.Where(r => r.ContributionType == "SSS").ExecuteDeleteAsync();
        }
        var run = await _payroll.LoadRunAsync(w.SupA, w.CompanyA);
        Assert.False(run.IsSuccess);
        Assert.Contains("SSS", run.Message);
    }

    [Fact]
    public async Task DeletingCompany_RemovesItsConfigurationOnly()
    {
        World w = await SeedAsync();
        long typeId = (await _config.SaveItemAsync(w.SupA, w.CompanyA, Uniform())).Data!.ItemTypeId;
        await _config.SaveItemAsync(w.SupB, w.CompanyB, Uniform());
        Assert.True((await _config.SaveContributionRatesAsync(w.SupA, w.CompanyA, "SSS", [new(0m, "PERCENT", 0.06m, 0.11m)])).IsSuccess);
        await using (var db = NewDb())
        {
            db.EmployeeAllowances.Add(new EmployeeAllowanceEntity { EmployeeId = w.EmployeeA, ItemTypeId = typeId, Amount = 1m, EffectiveDate = CutoffStart });
            await db.SaveChangesAsync();
        }

        Assert.True((await _companies.DeleteAsync(w.Admin, w.CompanyA)).IsSuccess);
        await using var check = NewDb();
        Assert.Equal(w.CompanyB, (await check.PayrollItemTypes.SingleAsync(t => t.CompanyId != null)).CompanyId);
        Assert.Equal(PayrollItemCodes.Contributions.Length + PayrollItemCodes.Loans.Length + 1, await check.PayrollItemTypes.CountAsync(t => t.CompanyId == null));
        Assert.Equal(Rates().Count, await check.ContributionRates.CountAsync());
        Assert.DoesNotContain((await _config.GetHistoryAsync(w.SupB, w.CompanyB)).Data!, h => h.ChangedBy == "Sup A");
    }

    [Fact]
    public void Calculator_ComputesOneCutoff()
    {
        // 1,000 a day is 125 an hour on an 8 hour shift.
        AttendanceRecord[] days =
        [
            Day(16, late: 60),
            Day(17, overtime: 120),
            Day(18, worked: 0m),
            Day(21, worked: 0.5m, undertime: 240),
            Day(22, undertime: 60),
            Day(1) // previous cutoff, ignored
        ];
        PayrollResult pay = PayrollCalculator.Compute(Employee(1000m), days, Rules());

        Assert.Equal(3500m, pay.BasicPay);
        Assert.Equal(312.50m, pay.OvertimePay);
        Assert.Equal(250m, pay.AttendanceDeduction); // 125 late + 125 undertime; absent time is simply not paid
        Assert.Equal((550m, 275m, 100m), (pay.Sss, pay.PhilHealth, pay.PagIbig)); // based on 1,000 x 22 days
        Assert.Equal(0m, pay.Tax);
        Assert.Equal(3812.50m - 1175m, pay.NetPay);
    }

    [Fact]
    public void Calculator_HourlyRate_FollowsTheWorkingHoursOfEachDay()
    {
        AttendanceRecord[] days =
        [
            Day(16, overtime: 60),                                 // 1,000 / 8 x 1.25
            Day(17, overtime: 60) with { ScheduledMinutes = 600 }, // 1,000 / 10 x 1.25
            Day(18, late: 30) with { ScheduledMinutes = 420 }      // 1,000 / 7 x 0.5
        ];
        PayrollResult pay = PayrollCalculator.Compute(Employee(1000m), days, Rules());
        Assert.Equal((156.25m + 125m, 71.43m), (pay.OvertimePay, pay.AttendanceDeduction));
    }

    [Fact]
    public void Calculator_PaysOnlyDaysWorked()
    {
        PayrollResult pay = PayrollCalculator.Compute(
            Employee(1000m), [Day(16), Day(17), Day(18, worked: 0.5m), Day(21, worked: 0m)], Rules());
        Assert.Equal(2500m, pay.BasicPay);
        Assert.Equal(0m, pay.AttendanceDeduction);
        Assert.Equal(550m, pay.Sss); // based on 1,000 x 22 days
    }

    [Fact]
    public void Calculator_TaxesPayAfterContributionsAndNonTaxableAllowances()
    {
        CompanyItemRule meal = new("X", "Meal", true, "SECOND_CUTOFF", "FIXED", 1000m, "ALL", false, new HashSet<long>());
        PayrollResult pay = PayrollCalculator.Compute(
            Employee(2000m), [.. Enumerable.Range(16, 10).Select(d => Day(d))], Rules(meal) with { Settings = TwentyDays });
        // 20,000 - 1,000 SSS - 500 PhilHealth - 100 Pag-IBIG = 18,400 -> 937.50 + 20% of 1,733
        Assert.Equal(1284.10m, pay.Tax);
        Assert.Equal(21000m, pay.GrossPay);
    }

    [Fact]
    public void Calculator_FirstCutoffOnlyContribution_SkipsSecondCutoff()
    {
        PayrollRules rules = Rules() with { ContributionFrequencies = new Dictionary<string, string> { ["SSS_EE"] = "FIRST_CUTOFF" } };
        Assert.Equal(0m, PayrollCalculator.Compute(Employee(1000m), [Day(16)], rules).Sss);
        PayrollRules first = rules with { Period = new PayrollPeriod(new(2026, 12, 1), new(2026, 12, 15), new(2026, 12, 15), 1) };
        Assert.Equal(1100m, PayrollCalculator.Compute(Employee(1000m), [Day(1)], first).Sss);
    }
}
