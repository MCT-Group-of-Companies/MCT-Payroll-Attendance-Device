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

public sealed class PayrollConfigurationTests : IDisposable
{
    // Clock is Dec 22, 2026, so the current cutoff is Dec 16-31.
    private static readonly DateOnly CutoffStart = new(2026, 12, 16);
    private static readonly DateOnly NextMonth = new(2027, 1, 1);

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<PayrollDbContext> _options;
    private readonly FixedClock _clock = new();
    private readonly FakeSupabaseAuthClient _supabaseAuth = new();
    private readonly AuthenticationService _auth;
    private readonly AuthorizationService _authz;
    private readonly CompanyService _companies;
    private readonly UserAccountService _users;
    private readonly EmployeeService _employees;
    private readonly PayrollConfigurationService _config;
    private readonly PayrollComputationService _payroll;

    public PayrollConfigurationTests()
    {
        _connection.Open();
        _connection.CreateFunction("btrim", (string? value) => value?.Trim());
        _options = new DbContextOptionsBuilder<PayrollDbContext>().UseSqlite(_connection).Options;
        using (var db = NewDb())
        {
            db.Database.EnsureCreated();
            foreach (string code in PayrollItemCodes.Contributions)
            {
                db.PayrollItemTypes.Add(new PayrollItemTypeEntity { ItemCode = code, ItemName = code, Category = "DEDUCTION" });
            }
            db.ContributionRates.AddRange(Rates());
            db.TaxBrackets.AddRange(Brackets());
            db.SaveChanges();
        }

        var audit = new AuditLogRepository(NewDb);
        _auth = new AuthenticationService(new AuthRepository(NewDb), new SessionRepository(NewDb), audit, _clock, new AuthSecurityOptions(), _supabaseAuth);
        _authz = new AuthorizationService(NewDb, audit, _clock);
        _companies = new CompanyService(_authz, NewDb, _clock);
        _users = new UserAccountService(_authz, NewDb, _clock, _supabaseAuth, () => "fake-admin-jwt");
        _employees = new EmployeeService(_authz, NewDb, audit, _clock);
        _config = new PayrollConfigurationService(_authz, NewDb, _clock);
        _payroll = new PayrollComputationService(_config, _employees, new AttendanceImportService(_authz, NewDb, _clock));
    }

    public void Dispose() => _connection.Dispose();

    private PayrollDbContext NewDb() => DbContextFactory.Create(_options);

    private static List<ContributionRateEntity> Rates() =>
    [
        new() { ContributionType = "SSS", RateType = "PERCENT", EmployeeShare = 0.05m, EmployerShare = 0.10m, EffectiveFrom = new(2025, 1, 1) },
        new() { ContributionType = "PHILHEALTH", RateType = "PERCENT", EmployeeShare = 0.025m, EmployerShare = 0.025m, EffectiveFrom = new(2025, 1, 1) },
        new() { ContributionType = "PAGIBIG", RateType = "FIXED", EmployeeShare = 200m, EmployerShare = 200m, EffectiveFrom = new(2025, 1, 1) }
    ];

    private static List<TaxBracketEntity> Brackets() =>
    [
        new() { PayBasis = "SEMI_MONTHLY", BracketFrom = 0m, BaseTax = 0m, Rate = 0m, EffectiveFrom = new(2023, 1, 1) },
        new() { PayBasis = "SEMI_MONTHLY", BracketFrom = 10417m, BaseTax = 0m, Rate = 0.15m, EffectiveFrom = new(2023, 1, 1) },
        new() { PayBasis = "SEMI_MONTHLY", BracketFrom = 16667m, BaseTax = 937.50m, Rate = 0.20m, EffectiveFrom = new(2023, 1, 1) }
    ];

    private sealed record World(string Admin, string SupA, string SupB, long CompanyA, long CompanyB, long EmployeeA, long EmployeeB);

    private async Task<World> SeedAsync()
    {
        Guid authId = _supabaseAuth.Register("admin@mct.local", "Password123!");
        await using (var db = NewDb())
        {
            db.Employees.Add(new EmployeeEntity
            {
                EmployeeCode = "ADM-001",
                EmployeeName = "Admin",
                EmployeeEmail = "admin@mct.local",
                Role = AuthRepository.RoleAdmin,
                AuthUserId = authId
            });
            await db.SaveChangesAsync();
        }
        string admin = await LoginAsync("admin@mct.local");
        long a = (await _companies.CreateAsync(admin, "Company A")).Data!.CompanyId;
        long b = (await _companies.CreateAsync(admin, "Company B")).Data!.CompanyId;
        await _users.CreateAsync(admin, new CreateUserRequest(null, "Sup A", "a@mct.local", "SUPERVISOR", "Password123!", [a]));
        await _users.CreateAsync(admin, new CreateUserRequest(null, "Sup B", "b@mct.local", "SUPERVISOR", "Password123!", [b]));
        long empA = (await _employees.CreateAsync(admin, new CreateEmployeeRequest(a, "EMP-A", "Ana", null, "Ops", "MONTHLY", 22000m))).Data!.EmployeeId;
        long empB = (await _employees.CreateAsync(admin, new CreateEmployeeRequest(b, "EMP-B", "Ben", null, "Ops", "MONTHLY", 22000m))).Data!.EmployeeId;
        return new World(admin, await LoginAsync("a@mct.local"), await LoginAsync("b@mct.local"), a, b, empA, empB);
    }

    private async Task<string> LoginAsync(string email) =>
        (await _auth.LoginAsync(new LoginRequest(email, "Password123!"))).SessionToken!;

    private static SaveItemRequest Uniform(decimal amount = 150m, long? id = null, DateOnly? from = null, IReadOnlyList<long>? employees = null) =>
        new(id, "Uniform", false, "EVERY_PERIOD", "FIXED", amount, employees is null ? "ALL" : "SELECTED", true, from ?? CutoffStart, null, employees ?? []);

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
        Assert.Equal(ServiceErrorCode.NotFound, (await _config.SaveItemAsync(w.SupB, w.CompanyB, Uniform(1m, saved.Data))).ErrorCode);
        Assert.Equal(ServiceErrorCode.NotFound, (await _config.StopItemAsync(w.SupB, w.CompanyB, saved.Data)).ErrorCode);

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
        long id = (await _config.SaveItemAsync(w.SupA, w.CompanyA, Uniform(150m))).Data;
        Assert.True((await _config.SaveItemAsync(w.SupA, w.CompanyA, Uniform(200m, id, NextMonth))).IsSuccess);
        Assert.False((await _config.SaveItemAsync(w.SupA, w.CompanyA, Uniform(1m, id, CutoffStart.AddDays(-1)))).IsSuccess);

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
        long started = (await _config.SaveItemAsync(w.SupA, w.CompanyA, Uniform())).Data;
        Assert.True((await _config.StopItemAsync(w.SupA, w.CompanyA, started)).IsSuccess);
        Assert.Equal(new DateOnly(2026, 12, 31), Assert.Single((await _config.ListItemsAsync(w.SupA, w.CompanyA)).Data!.Items).EffectiveTo);

        long future = (await _config.SaveItemAsync(w.SupB, w.CompanyB, Uniform(from: NextMonth))).Data;
        Assert.True((await _config.StopItemAsync(w.SupB, w.CompanyB, future)).IsSuccess);
        Assert.True((await _config.SaveItemAsync(w.SupB, w.CompanyB, Uniform())).IsSuccess);
    }

    [Fact]
    public async Task Settings_ArePerCompanyDatedAndValidated()
    {
        World w = await SeedAsync();
        var days = new Dictionary<string, decimal> { [PayrollSettingCatalog.WorkingDaysPerMonth] = 26m };
        Assert.True((await _config.SaveSettingsAsync(w.SupA, w.CompanyA, SettingSection.Salary, days, CutoffStart)).IsSuccess);
        Assert.Equal(26m, (await RulesAsync(w.SupA, w.CompanyA)).Settings[PayrollSettingCatalog.WorkingDaysPerMonth]);
        Assert.Equal(22m, (await RulesAsync(w.SupB, w.CompanyB)).Settings[PayrollSettingCatalog.WorkingDaysPerMonth]);

        days[PayrollSettingCatalog.WorkingDaysPerMonth] = 24m;
        Assert.True((await _config.SaveSettingsAsync(w.SupA, w.CompanyA, SettingSection.Salary, days, NextMonth)).IsSuccess);
        var setting = (await _config.GetSettingsAsync(w.SupA, w.CompanyA)).Data!.Settings
            .Single(s => s.Definition.Key == PayrollSettingCatalog.WorkingDaysPerMonth);
        Assert.Equal((26m, 24m, NextMonth), (setting.Value, setting.UpcomingValue!.Value, setting.UpcomingFrom!.Value));

        days[PayrollSettingCatalog.WorkingDaysPerMonth] = 0m;
        Assert.False((await _config.SaveSettingsAsync(w.SupA, w.CompanyA, SettingSection.Salary, days, NextMonth)).IsSuccess);

        var schedule = new Dictionary<string, decimal> { [PayrollSettingCatalog.FirstCutoffEndDay] = 10m };
        Assert.False((await _config.SaveSettingsAsync(w.SupA, w.CompanyA, SettingSection.Schedule, schedule, CutoffStart)).IsSuccess);
        Assert.True((await _config.SaveSettingsAsync(w.SupA, w.CompanyA, SettingSection.Schedule, schedule, NextMonth)).IsSuccess);
        _clock.Now = new DateTimeOffset(2027, 1, 12, 4, 0, 0, TimeSpan.Zero);
        PayrollPeriod period = (await RulesAsync(await LoginAsync("a@mct.local"), w.CompanyA)).Period;
        Assert.Equal((new DateOnly(2027, 1, 11), new DateOnly(2027, 1, 31), 2), (period.Start, period.End, period.Cutoff));
    }

    [Fact]
    public async Task GovernmentRates_AreEditableBySupervisorOnlyAndApplyToTheirCompanyOnly()
    {
        World w = await SeedAsync();
        ContributionRateInput[] rows = [new(0m, "PERCENT", 0.06m, 0.11m)];
        Assert.Equal(ServiceErrorCode.Forbidden, (await _config.SaveContributionRatesAsync(w.Admin, w.CompanyA, "SSS", NextMonth, rows)).ErrorCode);
        Assert.Equal(ServiceErrorCode.Forbidden, (await _config.SaveTaxBracketsAsync(w.Admin, w.CompanyA, NextMonth, [new(0m, 0m, 0m)])).ErrorCode);
        Assert.Equal(ServiceErrorCode.Forbidden, (await _config.GetGovernmentRatesAsync(w.Admin, w.CompanyA)).ErrorCode);
        Assert.Equal(ServiceErrorCode.Forbidden, (await _config.SaveContributionRatesAsync(w.SupA, w.CompanyB, "SSS", NextMonth, rows)).ErrorCode);
        Assert.Equal(ServiceErrorCode.Forbidden, (await _config.SaveTaxBracketsAsync(w.SupA, w.CompanyB, NextMonth, [new(0m, 0m, 0m)])).ErrorCode);
        Assert.Equal(ServiceErrorCode.Forbidden, (await _config.ListItemsAsync(w.Admin, w.CompanyA)).ErrorCode);
        Assert.True((await _config.GetGovernmentRatesAsync(w.SupA, w.CompanyA)).IsSuccess);

        Assert.False((await _config.SaveContributionRatesAsync(w.SupA, w.CompanyA, "SSS", NextMonth, [new(100m, "PERCENT", 0.06m, 0.11m)])).IsSuccess);
        Assert.True((await _config.SaveContributionRatesAsync(w.SupA, w.CompanyA, "SSS", NextMonth, rows)).IsSuccess);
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
        var february = new DateOnly(2027, 2, 1);
        Assert.True((await _config.SaveContributionRatesAsync(supB, w.CompanyB, "SSS", february, [new(0m, "PERCENT", 0.07m, 0.12m)])).IsSuccess);
        Assert.True((await _config.SaveTaxBracketsAsync(supB, w.CompanyB, february, [new(0m, 0m, 0m), new(12000m, 0m, 0.15m)])).IsSuccess);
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
        long typeId = (await _config.SaveItemAsync(w.SupA, w.CompanyA, Uniform())).Data;
        await _config.SaveItemAsync(w.SupB, w.CompanyB, Uniform());
        Assert.True((await _config.SaveContributionRatesAsync(w.SupA, w.CompanyA, "SSS", NextMonth, [new(0m, "PERCENT", 0.06m, 0.11m)])).IsSuccess);
        await using (var db = NewDb())
        {
            db.EmployeeAllowances.Add(new EmployeeAllowanceEntity { EmployeeId = w.EmployeeA, ItemTypeId = typeId, Amount = 1m, EffectiveDate = CutoffStart });
            await db.SaveChangesAsync();
        }

        Assert.True((await _companies.DeleteAsync(w.Admin, w.CompanyA)).IsSuccess);
        await using var check = NewDb();
        Assert.Equal(w.CompanyB, (await check.PayrollItemTypes.SingleAsync(t => t.CompanyId != null)).CompanyId);
        Assert.Equal(PayrollItemCodes.Contributions.Length, await check.PayrollItemTypes.CountAsync(t => t.CompanyId == null));
        Assert.Equal(Rates().Count, await check.ContributionRates.CountAsync());
        Assert.DoesNotContain((await _config.GetHistoryAsync(w.SupB, w.CompanyB)).Data!, h => h.ChangedBy == "Sup A");
    }

    [Fact]
    public void Calculator_MonthlyEmployee_ComputesOneCutoff()
    {
        // 22,000 / 22 = 1,000 a day, 125 an hour.
        AttendanceRecord[] days =
        [
            Day(16, late: 60),
            Day(17, overtime: 120),
            Day(18, worked: 0m),
            Day(21, worked: 0.5m, undertime: 240),
            Day(1, worked: 0m) // previous cutoff, ignored
        ];
        PayrollResult pay = PayrollCalculator.Compute(Employee("MONTHLY", 22000m), days, Rules());

        Assert.Equal(11000m, pay.BasicPay);
        Assert.Equal(312.50m, pay.OvertimePay);
        Assert.Equal(1625m, pay.AttendanceDeduction); // 125 late + 1,000 absent + 500 half day
        Assert.Equal((550m, 275m, 100m), (pay.Sss, pay.PhilHealth, pay.PagIbig));
        Assert.Equal(0m, pay.Tax);
        Assert.Equal(11312.50m - 2550m, pay.NetPay);
    }

    [Fact]
    public void Calculator_DailyEmployee_IsPaidForDaysWorked()
    {
        PayrollResult pay = PayrollCalculator.Compute(
            Employee("DAILY", 1000m), [Day(16), Day(17), Day(18, worked: 0.5m), Day(21, worked: 0m)], Rules());
        Assert.Equal(2500m, pay.BasicPay);
        Assert.Equal(0m, pay.AttendanceDeduction);
        Assert.Equal(550m, pay.Sss); // based on 1,000 x 22 days
    }

    [Fact]
    public void Calculator_TaxesPayAfterContributionsAndNonTaxableAllowances()
    {
        CompanyItemRule meal = new("X", "Meal", true, "SECOND_CUTOFF", "FIXED", 1000m, "ALL", false, new HashSet<long>());
        PayrollResult pay = PayrollCalculator.Compute(Employee("MONTHLY", 40000m), [], Rules(meal));
        // 20,000 - 1,000 SSS - 500 PhilHealth - 100 Pag-IBIG = 18,400 -> 937.50 + 20% of 1,733
        Assert.Equal(1284.10m, pay.Tax);
        Assert.Equal(21000m, pay.GrossPay);
    }

    [Fact]
    public void Calculator_FirstCutoffOnlyContribution_SkipsSecondCutoff()
    {
        PayrollRules rules = Rules() with { ContributionFrequencies = new Dictionary<string, string> { ["SSS_EE"] = "FIRST_CUTOFF" } };
        Assert.Equal(0m, PayrollCalculator.Compute(Employee("MONTHLY", 22000m), [], rules).Sss);
        PayrollRules first = rules with { Period = new PayrollPeriod(new(2026, 12, 1), new(2026, 12, 15), new(2026, 12, 15), 1) };
        Assert.Equal(1100m, PayrollCalculator.Compute(Employee("MONTHLY", 22000m), [], first).Sss);
    }

    private async Task<PayrollRules> RulesAsync(string token, long companyId)
    {
        var result = await _config.GetPayrollRulesAsync(token, companyId);
        Assert.True(result.IsSuccess, result.Message);
        return result.Data![0];
    }

    private static PayrollRules Rules(params CompanyItemRule[] items) => new(
        new PayrollPeriod(CutoffStart, new(2026, 12, 31), new(2026, 12, 31), 2),
        SettingsSnapshot.Defaults,
        Rates(),
        Brackets(),
        new Dictionary<string, string>(),
        items);

    private static EmployeeRecord Employee(string salaryType, decimal salary) => new(
        "EMP-1", "E", "Employee", "Company", "Ops", "Staff", "Regular", "Active", DateTime.MinValue, "", "",
        salary, 0m, [], SalaryType: salaryType, DatabaseId: 1);

    private static AttendanceRecord Day(int day, decimal worked = 1m, int late = 0, int overtime = 0, int undertime = 0) => new(
        "EMP-1", "E", "Employee", "Staff", "Company", new DateTime(2026, 12, day), null, null, null, null,
        overtime, late, 0, "", worked == 0m ? "Absent" : "Early", DaysWorked: worked, UndertimeMinutes: undertime);

    private sealed class FixedClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 22, 4, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
