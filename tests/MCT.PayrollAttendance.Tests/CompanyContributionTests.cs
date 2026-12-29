using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Tests;

/// <summary>Contributions a company adds besides SSS, PhilHealth, and Pag-IBIG. The current cutoff is Dec 16-31, 2026.</summary>
public sealed class CompanyContributionTests : PayrollTestBase
{
    private static SaveContributionRequest New(string name, string rateType, decimal employee, decimal employer, bool beforeTax = false) =>
        new(null, name, "ALL", beforeTax, [], "EVERY_PERIOD", new ContributionRateInput(0m, rateType, employee, employer));

    private async Task<CompanyContributionDto> OwnAsync(World w) =>
        Assert.Single((await _config.ListItemsAsync(w.SupA, w.CompanyA)).Data!.Contributions);

    private async Task<PayrollResult> PayAsync(World w, DateOnly? start = null)
    {
        var sheet = await _runs.GetAsync(w.SupA, w.CompanyA, start);
        Ok(sheet);
        return Assert.Single(sheet.Data!.Rows).Pay;
    }

    [Fact]
    public async Task PercentFollowsTheMonthlySalary_FixedIsTheSameAmount_AndBothAreHalvedPerCutoff()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        decimal monthly = 1000m * (await RulesAsync(w)).Settings[PayrollSettingCatalog.WorkingDaysPerMonth];
        Ok(await _config.SaveContributionAsync(w.SupA, w.CompanyA, New("Provident Fund", "PERCENT", 0.02m, 0.03m)));
        Ok(await _config.SaveContributionAsync(w.SupA, w.CompanyA, New("HMO", "FIXED", 300m, 500m)));

        PayrollResult pay = await PayAsync(w);
        decimal Line(string label) => pay.Lines.Single(l => l.Label == label).Amount;
        Assert.Equal((monthly * 0.02m / 2m, monthly * 0.03m / 2m), (Line("Provident Fund"), Line("Provident Fund (employer)")));
        Assert.Equal((150m, 250m), (Line("HMO"), Line("HMO (employer)")));
        Assert.Equal(PayLineKind.Employer, pay.Lines.Single(l => l.Label == "HMO (employer)").Kind);
        Assert.Equal(Line("Provident Fund") + 150m, pay.CompanyDeductions);
    }

    [Fact]
    public async Task ApprovedPayroll_KeepsBothSharesAfterTheRatesChange()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        Ok(await _config.SaveContributionAsync(w.SupA, w.CompanyA, New("HMO", "FIXED", 300m, 500m)));
        PayrollResult before = await PayAsync(w);
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));

        var change = await _config.SaveContributionRatesAsync(w.SupA, w.CompanyA, (await OwnAsync(w)).Code, [new(0m, "FIXED", 900m, 900m)]);
        Ok(change);
        Assert.Equal(NextMonth, change.Data);
        PayrollResult after = await PayAsync(w);
        Assert.Equal((before.NetPay, before.EmployerContributions), (after.NetPay, after.EmployerContributions));

        // The employer line must not become a type that other companies see.
        await using var db = NewDb();
        Assert.Equal(2, await db.PayrollItemTypes.CountAsync(t => t.CompanyId == w.CompanyA));
        Assert.False(await db.PayrollItemTypes.AnyAsync(t => t.CompanyId == null && t.ItemName.StartsWith("HMO")));
    }

    [Fact]
    public async Task BeforeTax_LowersTheTaxablePay_AndNoPayMeansNothingIsDeducted()
    {
        World w = await SeedAsync();
        Ok(await _config.SaveContributionAsync(w.SupA, w.CompanyA, New("HMO", "FIXED", 300m, 0m, beforeTax: true)));
        Assert.DoesNotContain((await PayAsync(w)).Lines, l => l.Label == "HMO");

        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        decimal before = (await PayAsync(w)).TaxableIncome!.Value;
        CompanyContributionDto own = await OwnAsync(w);
        Ok(await _config.SaveContributionAsync(w.SupA, w.CompanyA, new(own.ItemTypeId, "HMO", "ALL", false, [])));
        Assert.Equal(before + 150m, (await PayAsync(w)).TaxableIncome);
    }

    [Fact]
    public async Task EditingWhoPays_KeepsAScheduleChangeThatIsAlreadyDated()
    {
        World w = await SeedAsync();
        Ok(await _config.SaveContributionAsync(w.SupA, w.CompanyA, New("HMO", "FIXED", 300m, 0m)));
        CompanyContributionDto own = await OwnAsync(w);
        var moved = await _config.SaveContributionFrequencyAsync(w.SupA, w.CompanyA, own.Code, "FIRST_CUTOFF");
        Ok(moved);
        Assert.Equal(NextMonth, moved.Data);

        Ok(await _config.SaveContributionAsync(w.SupA, w.CompanyA, new(own.ItemTypeId, "Health Plan", "SELECTED", true, [w.EmployeeA])));
        CompanyItemsDto items = (await _config.ListItemsAsync(w.SupA, w.CompanyA)).Data!;
        ContributionFrequencyDto frequency = items.ContributionFrequencies.Single(f => f.Code == own.Code);
        Assert.Equal(("FIRST_CUTOFF", "EVERY_PERIOD"), (frequency.Frequency, frequency.CurrentFrequency));
        await using var db = NewDb();
        var rules = await db.PayrollItemRules.Include(r => r.Employees).Where(r => r.ItemTypeId == own.ItemTypeId).ToListAsync();
        Assert.Equal(2, rules.Count);
        Assert.All(rules, r => Assert.Equal(("SELECTED", false, w.EmployeeA), (r.Eligibility, r.IsTaxable, Assert.Single(r.Employees).EmployeeId)));
        Assert.True(await db.PayrollItemTypes.AnyAsync(t => t.ItemName == "Health Plan (employer)"));
    }

    [Fact]
    public async Task Stop_KeepsTheCurrentCutoff_AndEditStartsItAgain()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        Ok(await _config.SaveContributionAsync(w.SupA, w.CompanyA, New("HMO", "FIXED", 300m, 0m)));
        CompanyContributionDto own = await OwnAsync(w);
        Ok(await _config.StopItemAsync(w.SupA, w.CompanyA, own.ItemTypeId));
        Assert.Contains((await PayAsync(w)).Lines, l => l.Label == "HMO");
        Assert.False((await _config.SaveContributionFrequencyAsync(w.SupA, w.CompanyA, own.Code, "FIRST_CUTOFF")).IsSuccess);

        Ok(await _config.SaveContributionAsync(w.SupA, w.CompanyA, new(own.ItemTypeId, "HMO", "ALL", false, [])));
        await using var db = NewDb();
        Assert.Null(Assert.Single(await db.PayrollItemRules.Where(r => r.ItemTypeId == own.ItemTypeId).ToListAsync()).EffectiveTo);
    }

    [Fact]
    public async Task ContributionsAreSeparateByCompanyAndFromCategories()
    {
        World w = await SeedAsync();
        Assert.False((await _config.SaveContributionAsync(w.SupA, w.CompanyA, New("sss", "FIXED", 1m, 0m))).IsSuccess);
        Assert.False((await _config.SaveContributionAsync(w.SupA, w.CompanyA, New("HMO", "PERCENT", 2m, 0m))).IsSuccess);
        Assert.False((await _config.SaveContributionAsync(w.SupA, w.CompanyA, New("HMO", "FIXED", 0m, 0m))).IsSuccess);
        Assert.Equal(ServiceErrorCode.Forbidden, (await _config.SaveContributionAsync(w.SupB, w.CompanyA, New("HMO", "FIXED", 1m, 0m))).ErrorCode);
        Ok(await _config.SaveContributionAsync(w.SupA, w.CompanyA, New("HMO", "FIXED", 300m, 0m)));
        Assert.Equal(ServiceErrorCode.Conflict, (await _config.SaveContributionAsync(w.SupA, w.CompanyA, New("hmo", "FIXED", 1m, 0m))).ErrorCode);

        CompanyContributionDto own = await OwnAsync(w);
        Assert.Empty((await _config.ListItemsAsync(w.SupA, w.CompanyA)).Data!.Items);
        Assert.Empty((await _config.ListItemsAsync(w.SupB, w.CompanyB)).Data!.Contributions);
        Assert.Equal(ServiceErrorCode.NotFound,
            (await _config.SaveContributionRatesAsync(w.SupB, w.CompanyB, own.Code, [new(0m, "FIXED", 1m, 1m)])).ErrorCode);
        Assert.Equal(ServiceErrorCode.NotFound,
            (await _config.SaveContributionFrequencyAsync(w.SupB, w.CompanyB, own.Code, "FIRST_CUTOFF")).ErrorCode);
        // Saving it as a plain category would drop its rates.
        Assert.False((await _config.SaveItemAsync(w.SupA, w.CompanyA, new SaveItemRequest(
            own.ItemTypeId, "HMO", false, "EVERY_PERIOD", "FIXED", 5m, "ALL", true, null, []))).IsSuccess);
    }

    private async Task<PayrollRules> RulesAsync(World w) =>
        (await _config.GetPayrollRulesAsync(w.SupA, w.CompanyA)).Data![0];
}
