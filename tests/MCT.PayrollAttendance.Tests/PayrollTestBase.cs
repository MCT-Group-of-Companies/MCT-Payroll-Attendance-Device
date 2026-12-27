using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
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

/// <summary>Two companies with one Supervisor and one employee each, on an in-memory database.</summary>
public abstract class PayrollTestBase : IDisposable
{
    // Clock is Dec 22, 2026, so the current cutoff is Dec 16-31.
    protected static readonly DateOnly CutoffStart = new(2026, 12, 16);
    protected static readonly DateOnly NextMonth = new(2027, 1, 1);

    // Each context gets its own connection, as in the app, so screens can load several things at once.
    // This connection keeps the in-memory database alive.
    protected readonly SqliteConnection _connection = new($"Data Source=file:mct-{Guid.NewGuid():N}?mode=memory&cache=shared");
    protected readonly DbContextOptions<PayrollDbContext> _options;
    protected readonly FixedClock _clock = new();
    private protected readonly FakeSupabaseAuthClient _supabaseAuth = new();
    protected readonly AuthenticationService _auth;
    protected readonly AuthorizationService _authz;
    protected readonly CompanyService _companies;
    protected readonly UserAccountService _users;
    protected readonly EmployeeService _employees;
    protected readonly PayrollConfigurationService _config;
    protected readonly PayrollComputationService _payroll;
    protected readonly AttendanceImportService _attendance;
    protected readonly PayrollRunService _runs;
    protected readonly LoanService _loans;
    protected readonly EmployeeDeductionSettingsService _deductions;
    protected readonly ShiftService _shifts;

    protected PayrollTestBase()
    {
        _connection.Open();
        AddFunctions(_connection);
        _options = new DbContextOptionsBuilder<PayrollDbContext>()
            .UseSqlite(_connection.ConnectionString)
            .AddInterceptors(new FunctionsOnOpen())
            .Options;
        using (var db = NewDb())
        {
            db.Database.EnsureCreated();
            foreach (string code in PayrollItemCodes.Contributions.Concat(PayrollItemCodes.Loans).Append(PayrollItemCodes.Tax))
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
        _users = new UserAccountService(
            _authz,
            NewDb,
            _clock,
            _supabaseAuth,
            () => "fake-admin-jwt",
            new FakeEmailService(),
            new FixedPasswordGenerator("Password123!"));
        _employees = new EmployeeService(_authz, NewDb, audit, _clock);
        _config = new PayrollConfigurationService(_authz, NewDb, _clock);
        _attendance = new AttendanceImportService(_authz, NewDb, _clock);
        _payroll = new PayrollComputationService(_config, _employees, _attendance);
        _runs = new PayrollRunService(_authz, _payroll, NewDb, _clock);
        _loans = new LoanService(_authz, NewDb, _clock);
        _deductions = new EmployeeDeductionSettingsService(_authz, NewDb, _clock);
        _shifts = new ShiftService(_authz, NewDb, _clock);
    }

    private static void AddFunctions(SqliteConnection connection) =>
        connection.CreateFunction("btrim", (string? value) => value?.Trim());

    private sealed class FunctionsOnOpen : DbConnectionInterceptor
    {
        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) =>
            AddFunctions((SqliteConnection)connection);

        public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken ct = default)
        {
            AddFunctions((SqliteConnection)connection);
            return Task.CompletedTask;
        }
    }

    public virtual void Dispose()
    {
        _connection.Dispose();
        GC.SuppressFinalize(this);
    }

    protected PayrollDbContext NewDb() => DbContextFactory.Create(_options);

    protected static List<ContributionRateEntity> Rates() =>
    [
        new() { ContributionType = "SSS", RateType = "PERCENT", EmployeeShare = 0.05m, EmployerShare = 0.10m, EffectiveFrom = new(2025, 1, 1) },
        new() { ContributionType = "PHILHEALTH", RateType = "PERCENT", EmployeeShare = 0.025m, EmployerShare = 0.025m, EffectiveFrom = new(2025, 1, 1) },
        new() { ContributionType = "PAGIBIG", RateType = "FIXED", EmployeeShare = 200m, EmployerShare = 200m, EffectiveFrom = new(2025, 1, 1) }
    ];

    protected static List<TaxBracketEntity> Brackets() =>
    [
        new() { PayBasis = "SEMI_MONTHLY", BracketFrom = 0m, BaseTax = 0m, Rate = 0m, EffectiveFrom = new(2023, 1, 1) },
        new() { PayBasis = "SEMI_MONTHLY", BracketFrom = 10417m, BaseTax = 0m, Rate = 0.15m, EffectiveFrom = new(2023, 1, 1) },
        new() { PayBasis = "SEMI_MONTHLY", BracketFrom = 16667m, BaseTax = 937.50m, Rate = 0.20m, EffectiveFrom = new(2023, 1, 1) }
    ];

    protected sealed record World(string Admin, string SupA, string SupB, long CompanyA, long CompanyB, long EmployeeA, long EmployeeB);

    protected async Task<World> SeedAsync()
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
        await _users.CreateAsync(admin, new CreateUserRequest(null, "Sup A", "a@mct.local", "SUPERVISOR", [a], BasicSalary: 1000m));
        await _users.CreateAsync(admin, new CreateUserRequest(null, "Sup B", "b@mct.local", "SUPERVISOR", [b], BasicSalary: 1000m));
        await using (var db = NewDb())
        {
            await db.Employees
                .Where(e => e.EmployeeEmail == "a@mct.local" || e.EmployeeEmail == "b@mct.local")
                .ExecuteUpdateAsync(s => s
                    .SetProperty(e => e.MustChangePassword, false)
                    .SetProperty(e => e.TempPasswordExpiresAt, (DateTimeOffset?)null));
        }
        long empA = (await _employees.CreateAsync(admin, new CreateEmployeeRequest(a, "EMP-A", "Ana", null, 1000m))).Data!.EmployeeId;
        long empB = (await _employees.CreateAsync(admin, new CreateEmployeeRequest(b, "EMP-B", "Ben", null, 1000m))).Data!.EmployeeId;
        return new World(admin, await LoginAsync("a@mct.local"), await LoginAsync("b@mct.local"), a, b, empA, empB);
    }

    protected async Task<string> LoginAsync(string email) =>
        (await _auth.LoginAsync(new LoginRequest(email, "Password123!"))).SessionToken!;

    protected static void Ok<T>(ServiceResult<T> result) => Assert.True(result.IsSuccess, result.Message);

    /// <summary>A typed day without punches, 1,000 of pay each for the seeded employees.</summary>
    protected async Task AddDaysAsync(long companyId, long employeeId, DateOnly first, int count = 1, string status = "PRESENT", decimal worked = 1m)
    {
        await using var db = NewDb();
        db.AttendanceRecords.AddRange(Enumerable.Range(0, count).Select(i => new AttendanceEntity
        {
            CompanyId = companyId,
            EmployeeId = employeeId,
            AttendanceDate = first.AddDays(i),
            AttendanceStatus = status,
            DaysWorked = worked
        }));
        await db.SaveChangesAsync();
    }

    /// <summary>Marks any remaining unrecorded working days in the cutoff as ABSENT (0 pay) so ReleaseAsync's unconfirmed guard passes.</summary>
    protected async Task FillRemainingCutoffDaysAbsentAsync(long companyId, long employeeId, DateOnly periodStart)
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

    /// <summary>Approves Dec 16 to 31 with three days worked, so new rules can only start in January.</summary>
    protected async Task ApproveCurrentCutoffAsync(string token, long companyId, long employeeId)
    {
        await AddDaysAsync(companyId, employeeId, CutoffStart, 3);
        Ok(await _runs.ApproveAsync(token, companyId, CutoffStart));
    }

    protected async Task<PayrollRules> RulesAsync(string token, long companyId)
    {
        var result = await _config.GetPayrollRulesAsync(token, companyId);
        Assert.True(result.IsSuccess, result.Message);
        return result.Data![0];
    }

    protected static PayrollRules Rules(params CompanyItemRule[] items) => new(
        new PayrollPeriod(CutoffStart, new(2026, 12, 31), new(2026, 12, 31), 2),
        SettingsSnapshot.Defaults,
        Rates(),
        Brackets(),
        new Dictionary<string, string>(),
        items)
    {
        DeductionSettings = Settings()
    };

    /// <summary>Settings of the test employee: company rate for everything, except the ones given.</summary>
    protected static IReadOnlyDictionary<long, IReadOnlyDictionary<string, DeductionSetting>> Settings(
        params (string Type, DeductionSetting Setting)[] changed)
    {
        var settings = DeductionTypes.All.ToDictionary(t => t, _ => new DeductionSetting(DeductionModes.CompanyRate));
        foreach (var (type, setting) in changed)
        {
            settings[type] = setting;
        }
        return new Dictionary<long, IReadOnlyDictionary<string, DeductionSetting>> { [1] = settings };
    }

    protected static EmployeeRecord Employee(decimal dailyRate) => new(
        "EMP-1", "E", "Employee", "Company", "Morning", "Active", DateTime.MinValue, "",
        dailyRate, 0m, [],
        DbEmployeeId: 1, DatabaseId: 1);

    protected static AttendanceRecord Day(int day, decimal worked = 1m, int late = 0, int overtime = 0, int undertime = 0) => new(
        "EMP-1", "E", "Employee", "Staff", "Company", new DateTime(2026, 12, day), null, null, null, null,
        overtime, late, 0, "", worked == 0m ? "Absent" : "Early", DaysWorked: worked, UndertimeMinutes: undertime);

    protected sealed class FixedClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 22, 4, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FakeEmailService : MCT.PayrollAttendance.Services.Email.IEmailService
    {
        public bool IsConfigured => true;
        public Task<ServiceResult<bool>> SendAsync(MCT.PayrollAttendance.Services.Email.EmailMessage message, CancellationToken ct = default)
            => Task.FromResult(ServiceResult<bool>.Ok(true));
    }

    private sealed class FixedPasswordGenerator(string password) : ISecurePasswordGenerator
    {
        public string Generate() => password;
    }
}
