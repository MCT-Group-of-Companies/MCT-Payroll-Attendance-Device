using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Admin;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Email;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Data.LocalMock;

/// <summary>
/// Isolated in-memory SQLite environment seeded with realistic supervisor data for local frontend inspection.
/// Never connects to the shared Supabase PostgreSQL database, Supabase Auth, or Supabase Storage.
/// </summary>
public sealed class LocalMockEnvironment : IDisposable
{
    public const string SupervisorEmail = "slosizante@gmail.com";
    public const string SupervisorName = "Reymie Gonzaga";
    public const string SupervisorCode = "SUP-001";
    public const string DefaultPassword = "MockPassword123!";
    public const string AdminEmail = "admin@mct.local";

    public const string CompanyBookworld = "Bookworld Systems Solutions & Technologies Corp";
    public const string CompanyFarEast = "Far East Asia Access Trading Corporation";
    public const string CompanyHospitality = "MCTolentino Hospitality Business Corporation";

    private readonly SqliteConnection _anchorConnection;
    private readonly DbContextOptions<PayrollDbContext> _options;

    public LocalMockAuthClient AuthClient { get; } = new();
    public LocalMockStorageClient StorageClient { get; } = new();
    public LocalMockEmailService EmailService { get; } = new();

    public long BookworldCompanyId { get; private set; }
    public long FarEastCompanyId { get; private set; }
    public long HospitalityCompanyId { get; private set; }
    public PayrollPeriod CurrentPeriod { get; private set; } = null!;
    public PayrollPeriod PreviousPeriod { get; private set; } = null!;
    public PayrollPeriod TwoCutoffsAgoPeriod { get; private set; } = null!;

    private LocalMockEnvironment(SqliteConnection anchorConnection, DbContextOptions<PayrollDbContext> options)
    {
        _anchorConnection = anchorConnection;
        _options = options;
    }

    public PayrollDbContext CreateDbContext() => DbContextFactory.Create(_options);

    public IAuthenticationService CreateAuthenticationService() =>
        new AuthenticationService(
            new AuthRepository(CreateDbContext),
            new SessionRepository(CreateDbContext),
            new AuditLogRepository(CreateDbContext),
            TimeProvider.System,
            new AuthSecurityOptions(),
            AuthClient);

    /// <summary>
    /// Creates and seeds the local mock environment on the thread pool so WinForms STA threads never deadlock.
    /// </summary>
    public static LocalMockEnvironment Start(DateOnly? today = null) =>
        Task.Run(() => StartAsync(today)).GetAwaiter().GetResult();

    public static async Task<LocalMockEnvironment> StartAsync(DateOnly? today = null, CancellationToken ct = default)
    {
        var anchor = new SqliteConnection($"Data Source=file:mct-local-mock-{Guid.NewGuid():N}?mode=memory&cache=shared");
        await anchor.OpenAsync(ct);
        AddSqliteFunctions(anchor);

        var options = new DbContextOptionsBuilder<PayrollDbContext>()
            .UseSqlite(anchor.ConnectionString)
            .AddInterceptors(new FunctionsOnOpen())
            .Options;

        var env = new LocalMockEnvironment(anchor, options);
        try
        {
            await env.SeedAsync(today ?? DateOnly.FromDateTime(DateTime.Today), ct);
            return env;
        }
        catch
        {
            env.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _anchorConnection.Dispose();
    }

    private static void AddSqliteFunctions(SqliteConnection connection) =>
        connection.CreateFunction("btrim", (string? value) => value?.Trim());

    private sealed class FunctionsOnOpen : DbConnectionInterceptor
    {
        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) =>
            AddSqliteFunctions((SqliteConnection)connection);

        public override Task ConnectionOpenedAsync(
            DbConnection connection,
            ConnectionEndEventData eventData,
            CancellationToken ct = default)
        {
            AddSqliteFunctions((SqliteConnection)connection);
            return Task.CompletedTask;
        }
    }

    private sealed class MutableClock(DateTimeOffset initial) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = initial;
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Local;
    }

    private sealed class FixedPasswordGenerator(string password) : ISecurePasswordGenerator
    {
        public string Generate() => password;
    }

    private async Task AdvanceClockAsync(MutableClock clock, DateTimeOffset next, CancellationToken ct)
    {
        clock.Now = next;
        await using var db = CreateDbContext();
        await db.AuthSessions
            .Where(s => s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.LastActivityAt, next)
                .SetProperty(x => x.ExpiresAt, next.AddDays(30)), ct);
    }

    private static DateTimeOffset AtLocal(DateOnly date, int hour, int minute = 0)
    {
        var local = date.ToDateTime(new TimeOnly(hour, minute), DateTimeKind.Unspecified);
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }

    private static T Expect<T>(ServiceResult<T> result, string step)
    {
        if (!result.IsSuccess)
        {
            throw new InvalidOperationException($"Local mock seed failed at '{step}': {result.Message}");
        }

        return result.Data!;
    }

    private static void ExpectOk<T>(ServiceResult<T> result, string step)
    {
        if (!result.IsSuccess)
        {
            throw new InvalidOperationException($"Local mock seed failed at '{step}': {result.Message}");
        }
    }

    private async Task SeedAsync(DateOnly today, CancellationToken ct)
    {
        var emptyHistory = new SettingHistory([]);
        CurrentPeriod = PaySchedule.ForDate(today, emptyHistory);
        PreviousPeriod = PaySchedule.ForDate(CurrentPeriod.Start.AddDays(-1), emptyHistory);
        TwoCutoffsAgoPeriod = PaySchedule.ForDate(PreviousPeriod.Start.AddDays(-1), emptyHistory);

        await using (var db = CreateDbContext())
        {
            await db.Database.EnsureCreatedAsync(ct);
            SeedReferenceData(db);
            await db.SaveChangesAsync(ct);
        }

        var clock = new MutableClock(AtLocal(TwoCutoffsAgoPeriod.Start, 9, 0));
        var auditRepo = new AuditLogRepository(CreateDbContext);
        var auth = new AuthenticationService(
            new AuthRepository(CreateDbContext),
            new SessionRepository(CreateDbContext),
            auditRepo,
            clock,
            new AuthSecurityOptions(),
            AuthClient);
        var authz = new AuthorizationService(CreateDbContext, auditRepo, clock);
        var companies = new CompanyService(authz, CreateDbContext, clock);
        var users = new UserAccountService(
            authz,
            CreateDbContext,
            clock,
            AuthClient,
            () => "local-mock-admin-jwt",
            EmailService,
            new FixedPasswordGenerator(DefaultPassword));
        var employees = new EmployeeService(
            authz,
            CreateDbContext,
            auditRepo,
            clock,
            AuthClient,
            () => "local-mock-admin-jwt");
        var shifts = new ShiftService(authz, CreateDbContext, clock);
        var config = new PayrollConfigurationService(authz, CreateDbContext, clock);
        var attendance = new AttendanceImportService(authz, CreateDbContext, clock, StorageClient);
        var computation = new PayrollComputationService(config, employees, attendance);
        var runs = new PayrollRunService(authz, computation, CreateDbContext, clock);
        var loans = new LoanService(authz, CreateDbContext, clock);
        var deductions = new EmployeeDeductionSettingsService(authz, CreateDbContext, clock);

        Guid adminAuthId = AuthClient.Register(AdminEmail, DefaultPassword);
        await using (var db = CreateDbContext())
        {
            db.Employees.Add(new EmployeeEntity
            {
                EmployeeCode = "ADM-001",
                EmployeeName = "Patricia Tayam",
                EmployeeEmail = AdminEmail,
                Role = AuthRepository.RoleAdmin,
                Status = "ACTIVE",
                AuthUserId = adminAuthId,
                DateHired = today.AddYears(-3),
                Shift = "MORNING",
                WorkingDays = "0111110",
                RestDays = 65,
                CreatedAt = clock.GetUtcNow(),
                UpdatedAt = clock.GetUtcNow()
            });
            await db.SaveChangesAsync(ct);
        }

        string adminToken = (await auth.LoginAsync(new LoginRequest(AdminEmail, DefaultPassword), "LOCAL-MOCK", ct)).SessionToken
            ?? throw new InvalidOperationException("Failed to sign in local mock admin during seeding.");

        BookworldCompanyId = Expect(await companies.CreateAsync(adminToken, CompanyBookworld, ct: ct), "create Bookworld").CompanyId;
        FarEastCompanyId = Expect(await companies.CreateAsync(adminToken, CompanyFarEast, ct: ct), "create Far East").CompanyId;
        HospitalityCompanyId = Expect(await companies.CreateAsync(adminToken, CompanyHospitality, ct: ct), "create Hospitality").CompanyId;

        ExpectOk(
            await users.CreateAsync(
                adminToken,
                new CreateUserRequest(
                    SupervisorCode,
                    SupervisorName,
                    SupervisorEmail,
                    AuthRepository.RoleSupervisor,
                    [BookworldCompanyId, FarEastCompanyId, HospitalityCompanyId],
                    BasicSalary: 1500m),
                ct),
            "create supervisor");

        await using (var db = CreateDbContext())
        {
            await db.Employees
                .Where(e => e.EmployeeEmail == SupervisorEmail)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(e => e.MustChangePassword, false)
                    .SetProperty(e => e.TempPasswordExpiresAt, (DateTimeOffset?)null), ct);
        }

        string supToken = (await auth.LoginAsync(new LoginRequest(SupervisorEmail, DefaultPassword), "LOCAL-MOCK", ct)).SessionToken
            ?? throw new InvalidOperationException("Failed to sign in local mock supervisor during seeding.");

        await SeedBookworldAsync(adminToken, supToken, today, clock, employees, shifts, config, loans, deductions, runs, ct);
        await SeedFarEastAsync(adminToken, supToken, today, clock, employees, shifts, config, loans, deductions, runs, ct);
        await SeedHospitalityAsync(adminToken, supToken, today, clock, employees, shifts, config, loans, deductions, runs, ct);

        // Clear temporary seeding sessions so the interactive app starts with a clean session state.
        await using (var db = CreateDbContext())
        {
            await db.AuthSessions.ExecuteDeleteAsync(ct);
        }
    }

    private static void SeedReferenceData(PayrollDbContext db)
    {
        (string Code, string Name, string Category)[] itemTypes =
        [
            (PayrollItemCodes.SssEmployee, "SSS (Employee)", "DEDUCTION"),
            (PayrollItemCodes.PhilHealthEmployee, "PhilHealth (Employee)", "DEDUCTION"),
            (PayrollItemCodes.PagIbigEmployee, "Pag-IBIG (Employee)", "DEDUCTION"),
            (PayrollItemCodes.SssEmployer, "SSS (Employer)", "EMPLOYER"),
            (PayrollItemCodes.PhilHealthEmployer, "PhilHealth (Employer)", "EMPLOYER"),
            (PayrollItemCodes.PagIbigEmployer, "Pag-IBIG (Employer)", "EMPLOYER"),
            (PayrollItemCodes.Tax, "Withholding Tax", "DEDUCTION"),
            (PayrollItemCodes.Overtime, "Overtime Pay", "EARNING"),
            (PayrollItemCodes.Allowance, "Allowance", "EARNING"),
            (PayrollItemCodes.HolidayPay, "Holiday Pay", "EARNING"),
            (PayrollItemCodes.RestDayPay, "Rest Day Pay", "EARNING"),
            (PayrollItemCodes.NightDifferential, "Night Differential", "EARNING"),
            (PayrollItemCodes.Bonus, "Bonus", "EARNING"),
            (PayrollItemCodes.AdvancePay, "Advance Pay", "EARNING"),
            (PayrollItemCodes.AttendanceDeduction, "Attendance Deduction", "DEDUCTION"),
            (PayrollItemCodes.Loan, "Salary Loan", "DEDUCTION"),
            (PayrollItemCodes.CashAdvance, "Cash Advance", "DEDUCTION"),
            (PayrollItemCodes.OtherDeduction, "Other Deduction", "DEDUCTION"),
            (PayrollItemCodes.CashBond, "Cash Bond", "DEDUCTION")
        ];

        foreach (var (code, name, category) in itemTypes)
        {
            db.PayrollItemTypes.Add(new PayrollItemTypeEntity
            {
                ItemCode = code,
                ItemName = name,
                Category = category
            });
        }

        db.ContributionRates.AddRange(
            new ContributionRateEntity { ContributionType = "SSS", RateType = "PERCENT", EmployeeShare = 0.05m, EmployerShare = 0.10m, EffectiveFrom = new(2025, 1, 1) },
            new ContributionRateEntity { ContributionType = "PHILHEALTH", RateType = "PERCENT", EmployeeShare = 0.025m, EmployerShare = 0.025m, EffectiveFrom = new(2025, 1, 1) },
            new ContributionRateEntity { ContributionType = "PAGIBIG", RateType = "FIXED", EmployeeShare = 200m, EmployerShare = 200m, EffectiveFrom = new(2025, 1, 1) });

        db.TaxBrackets.AddRange(
            new TaxBracketEntity { PayBasis = "SEMI_MONTHLY", BracketFrom = 0m, BaseTax = 0m, Rate = 0m, EffectiveFrom = new(2023, 1, 1) },
            new TaxBracketEntity { PayBasis = "SEMI_MONTHLY", BracketFrom = 10417m, BaseTax = 0m, Rate = 0.15m, EffectiveFrom = new(2023, 1, 1) },
            new TaxBracketEntity { PayBasis = "SEMI_MONTHLY", BracketFrom = 16667m, BaseTax = 937.50m, Rate = 0.20m, EffectiveFrom = new(2023, 1, 1) },
            new TaxBracketEntity { PayBasis = "SEMI_MONTHLY", BracketFrom = 33333m, BaseTax = 4270.70m, Rate = 0.25m, EffectiveFrom = new(2023, 1, 1) },
            new TaxBracketEntity { PayBasis = "SEMI_MONTHLY", BracketFrom = 83333m, BaseTax = 16770.70m, Rate = 0.30m, EffectiveFrom = new(2023, 1, 1) },
            new TaxBracketEntity { PayBasis = "SEMI_MONTHLY", BracketFrom = 333333m, BaseTax = 91770.70m, Rate = 0.35m, EffectiveFrom = new(2023, 1, 1) });
    }

    private sealed record SeededEmployee(
        long EmployeeId,
        string Code,
        string Name,
        string ShiftKind,
        string WorkingDays,
        DateOnly DateHired,
        bool IsActive);

    private async Task SeedBookworldAsync(
        string adminToken,
        string supToken,
        DateOnly today,
        MutableClock clock,
        EmployeeService employees,
        ShiftService shifts,
        PayrollConfigurationService config,
        LoanService loans,
        EmployeeDeductionSettingsService deductions,
        PayrollRunService runs,
        CancellationToken ct)
    {
        await AdvanceClockAsync(clock, AtLocal(TwoCutoffsAgoPeriod.Start, 9, 0), ct);
        long companyId = BookworldCompanyId;

        var existingShifts = Expect(await shifts.ListAsync(supToken, companyId, ct), "list Bookworld shifts");
        long morningShiftId = existingShifts[0].ShiftId;
        ExpectOk(
            await shifts.SaveAsync(
                supToken,
                companyId,
                new SaveShiftRequest(morningShiftId, "Morning Shift", new ShiftTimes(8 * 60, 17 * 60, 12 * 60, 60)),
                ct),
            "rename Bookworld morning shift");
        long midShiftId = Expect(
            await shifts.SaveAsync(
                supToken,
                companyId,
                new SaveShiftRequest(null, "Mid Shift", new ShiftTimes(13 * 60, 22 * 60, 17 * 60, 60)),
                ct),
            "create Bookworld mid shift").ShiftId;
        long nightShiftId = Expect(
            await shifts.SaveAsync(
                supToken,
                companyId,
                new SaveShiftRequest(null, "Night Shift", new ShiftTimes(22 * 60, 6 * 60, 2 * 60, 60)),
                ct),
            "create Bookworld night shift").ShiftId;

        (string Code, string Name, string Email, decimal Rate, string ShiftKind, long ShiftId, string WorkDays, short RestDays, DateOnly Hired, string Status)[] specs =
        [
            ("EMP-BKW-001", "Bernadette Balagot", "b.balagot@bookworld.local", 1250m, "MORNING", morningShiftId, "0111110", 65, TwoCutoffsAgoPeriod.Start.AddYears(-2), "ACTIVE"),
            ("EMP-BKW-002", "Angelo Reyes", "a.reyes@bookworld.local", 1850m, "MORNING", morningShiftId, "0111110", 65, TwoCutoffsAgoPeriod.Start.AddYears(-3), "ACTIVE"),
            ("EMP-BKW-003", "Maria Santos", "m.santos@bookworld.local", 1100m, "MORNING", morningShiftId, "0111110", 65, TwoCutoffsAgoPeriod.Start.AddMonths(-14), "ACTIVE"),
            ("EMP-BKW-004", "Kevin Tan", "k.tan@bookworld.local", 980m, "NIGHT", nightShiftId, "0111110", 65, TwoCutoffsAgoPeriod.Start.AddMonths(-18), "ACTIVE"),
            ("EMP-BKW-005", "Camille Mendoza", "c.mendoza@bookworld.local", 1420m, "MORNING", morningShiftId, "0111110", 65, TwoCutoffsAgoPeriod.Start.AddMonths(-22), "ACTIVE"),
            ("EMP-BKW-006", "Daniel Lim", "d.lim@bookworld.local", 920m, "NIGHT", nightShiftId, "0111111", 1, TwoCutoffsAgoPeriod.Start.AddDays(-35), "ACTIVE"),
            ("EMP-BKW-007", "Liza Cruz", "l.cruz@bookworld.local", 840m, "MID", midShiftId, "0111110", 65, TwoCutoffsAgoPeriod.Start.AddMonths(-9), "ACTIVE"),
            ("EMP-BKW-008", "Rafael Garcia", "r.garcia@bookworld.local", 680m, "MORNING", morningShiftId, "0111110", 65, TwoCutoffsAgoPeriod.Start.AddDays(-20), "ACTIVE"),
            ("EMP-BKW-009", "Elena Villanueva", "e.villanueva@bookworld.local", 790m, "MORNING", morningShiftId, "0111110", 65, TwoCutoffsAgoPeriod.Start.AddMonths(-11), "INACTIVE"),
            ("EMP-BKW-010", "Nicole Pascual", "n.pascual@bookworld.local", 1050m, "MID", midShiftId, "0111110", 65, TwoCutoffsAgoPeriod.Start.AddMonths(-7), "ACTIVE")
        ];

        var list = new List<SeededEmployee>();
        foreach (var s in specs)
        {
            IReadOnlyList<long> assigned = s.Code == "EMP-BKW-002"
                ? [BookworldCompanyId, FarEastCompanyId]
                : [BookworldCompanyId];
            var created = Expect(
                await employees.CreateAsync(
                    adminToken,
                    new CreateEmployeeRequest(
                        assigned,
                        s.Code,
                        s.Name,
                        s.Email,
                        "DAILY",
                        s.Rate,
                        s.Status,
                        DateHired: s.Hired,
                        Shift: s.ShiftKind == "NIGHT" ? "NIGHT" : "MORNING",
                        WorkingDays: s.WorkDays,
                        RestDays: s.RestDays,
                        ShiftId: s.ShiftId),
                    ct),
                $"create {s.Code}");
            list.Add(new SeededEmployee(created.EmployeeId, s.Code, s.Name, s.ShiftKind, s.WorkDays, s.Hired, s.Status == "ACTIVE"));

            if (s.Code == "EMP-BKW-005")
            {
                await SaveDeductionSettingsAsync(
                    deductions, supToken, companyId, created.EmployeeId,
                    sss: (DeductionModes.Custom, 1200m),
                    pagIbig: (DeductionModes.Custom, 300m),
                    ct: ct);
            }
            else if (s.Code == "EMP-BKW-008")
            {
                await SaveDeductionSettingsAsync(
                    deductions, supToken, companyId, created.EmployeeId,
                    tax: (DeductionModes.NotEnrolled, null),
                    ct: ct);
            }
            else
            {
                await SaveDeductionSettingsAsync(deductions, supToken, companyId, created.EmployeeId, ct: ct);
            }
        }

        // Payroll configuration items active across all three cutoffs.
        ExpectOk(
            await config.SaveItemAsync(
                supToken, companyId,
                new SaveItemRequest(null, "Rice Allowance", true, "EVERY_PERIOD", "FIXED", 750m, "ALL", false, null, []),
                ct: ct),
            "save Rice Allowance");
        ExpectOk(
            await config.SaveItemAsync(
                supToken, companyId,
                new SaveItemRequest(
                    null, "Transportation Allowance", true, "EVERY_PERIOD", "FIXED", 500m, "SELECTED", false, null,
                    list.Where(e => e.Code is "EMP-BKW-001" or "EMP-BKW-002" or "EMP-BKW-005" or "EMP-BKW-010").Select(e => e.EmployeeId).ToList()),
                ct: ct),
            "save Transportation Allowance");
        ExpectOk(
            await config.SaveItemAsync(
                supToken, companyId,
                new SaveItemRequest(null, "Uniform Deduction", false, "FIRST_CUTOFF", "FIXED", 150m, "ALL", false, null, []),
                ct: ct),
            "save Uniform Deduction");
        ExpectOk(
            await config.SaveContributionAsync(
                supToken, companyId,
                new SaveContributionRequest(
                    null, "HMO", "ALL", false, [], "EVERY_PERIOD",
                    new ContributionRateInput(0m, "FIXED", 350m, 550m)),
                ct: ct),
            "save HMO contribution");

        // Holidays in previous and current cutoffs.
        DateOnly prevHoliday = PickHolidayInPeriod(PreviousPeriod, 4);
        DateOnly currRegularHoliday = PickHolidayInPeriod(CurrentPeriod, 3);
        DateOnly currSpecialHoliday = PickHolidayInPeriod(CurrentPeriod, 6);
        ExpectOk(await config.SaveHolidayAsync(supToken, companyId, prevHoliday, "Foundation Day", HolidayType.Regular, ct: ct), "save previous regular holiday");
        ExpectOk(await config.SaveHolidayAsync(supToken, companyId, currRegularHoliday, "Company Regular Holiday", HolidayType.Regular, ct: ct), "save current regular holiday");
        ExpectOk(await config.SaveHolidayAsync(supToken, companyId, currSpecialHoliday, "Special Working Holiday", HolidayType.Special, ct: ct), "save current special holiday");

        // Loans, cash advances, and a cash bond with held balance after 2 released cutoffs.
        ExpectOk(await loans.CreateAsync(supToken, companyId, new CreateLoanRequest(list[0].EmployeeId, PayrollItemCodes.Loan, "SSS Salary Loan", 12000m, 1000m, false), ct), "create SSS loan");
        ExpectOk(await loans.CreateAsync(supToken, companyId, new CreateLoanRequest(list[1].EmployeeId, PayrollItemCodes.Loan, "Company Emergency Loan", 8000m, 800m, false), ct), "create emergency loan");
        ExpectOk(await loans.CreateAsync(supToken, companyId, new CreateLoanRequest(list[2].EmployeeId, PayrollItemCodes.CashAdvance, "Medical Cash Advance", 3000m, 500m, false), ct), "create medical CA");
        ExpectOk(await loans.CreateAsync(supToken, companyId, new CreateLoanRequest(list[3].EmployeeId, PayrollItemCodes.CashBond, "Equipment Cash Bond", 5000m, 500m, false), ct), "create cash bond");
        ExpectOk(await loans.CreateAsync(supToken, companyId, new CreateLoanRequest(list[4].EmployeeId, PayrollItemCodes.Loan, "Gadget Installment", 6000m, 600m, false), ct), "create gadget loan");
        ExpectOk(await loans.CreateAsync(supToken, companyId, new CreateLoanRequest(list[6].EmployeeId, PayrollItemCodes.CashAdvance, "Short-Term Cash Advance", 1000m, 500m, false), ct), "create short-term CA");

        var createdLoans = Expect(await loans.ListAsync(supToken, companyId, ct: ct), "list Bookworld loans");
        LoanDto gadgetLoan = createdLoans.Single(l => l.Description == "Gadget Installment");
        ExpectOk(await loans.SetStatusAsync(supToken, companyId, gadgetLoan.DeductionId, "SUSPENDED", ct), "suspend gadget loan");

        // Attendance, approval, and release for two cutoffs ago.
        await SeedCutoffAttendanceAsync(companyId, list, TwoCutoffsAgoPeriod, new HashSet<DateOnly>(), today, includeProjectedTail: false, clock.GetUtcNow(), seedOffset: 1, ct);
        await AdvanceClockAsync(clock, AtLocal(TwoCutoffsAgoPeriod.End, 17, 0), ct);
        await ApproveAndReleaseAsync(runs, supToken, companyId, TwoCutoffsAgoPeriod, ct);

        // Attendance, approval, and release for previous cutoff.
        await SeedCutoffAttendanceAsync(companyId, list, PreviousPeriod, new HashSet<DateOnly> { prevHoliday }, today, includeProjectedTail: false, clock.GetUtcNow(), seedOffset: 2, ct);
        await AdvanceClockAsync(clock, AtLocal(PreviousPeriod.End, 17, 0), ct);
        PayrollSheet prevReleased = await ApproveAndReleaseAsync(runs, supToken, companyId, PreviousPeriod, ct);

        // Attendance for current cutoff (up to today + 2 projected days).
        await AdvanceClockAsync(clock, DateTimeOffset.Now, ct);
        await SeedCutoffAttendanceAsync(
            companyId,
            list,
            CurrentPeriod,
            new HashSet<DateOnly> { currRegularHoliday, currSpecialHoliday },
            today,
            includeProjectedTail: true,
            clock.GetUtcNow(),
            seedOffset: 3,
            ct);

        // Manual payroll edit on one active employee in the open current payroll.
        ExpectOk(
            await runs.SaveEditsAsync(
                supToken,
                companyId,
                CurrentPeriod.Start,
                list[1].EmployeeId,
                new PayrollAdjustments(Bonus: 1500m, Remarks: "Q4 client delivery bonus"),
                ct),
            "save Bookworld payroll edit");

        // Seed committed attendance file (stored in local mock storage), staged draft batch, and attendance adjustment.
        await SeedAttendanceFilesAndAdjustmentAsync(
            companyId,
            list,
            prevReleased,
            prevHoliday,
            today,
            ct);
    }

    private async Task SeedFarEastAsync(
        string adminToken,
        string supToken,
        DateOnly today,
        MutableClock clock,
        EmployeeService employees,
        ShiftService shifts,
        PayrollConfigurationService config,
        LoanService loans,
        EmployeeDeductionSettingsService deductions,
        PayrollRunService runs,
        CancellationToken ct)
    {
        await AdvanceClockAsync(clock, AtLocal(PreviousPeriod.Start, 9, 0), ct);
        long companyId = FarEastCompanyId;

        var existingShifts = Expect(await shifts.ListAsync(supToken, companyId, ct), "list Far East shifts");
        long morningShiftId = existingShifts[0].ShiftId;
        ExpectOk(
            await shifts.SaveAsync(
                supToken,
                companyId,
                new SaveShiftRequest(morningShiftId, "Morning Shift", new ShiftTimes(8 * 60, 17 * 60, 12 * 60, 60)),
                ct),
            "rename Far East morning shift");
        long nightShiftId = Expect(
            await shifts.SaveAsync(
                supToken,
                companyId,
                new SaveShiftRequest(null, "Night Shift", new ShiftTimes(22 * 60, 6 * 60, 2 * 60, 60)),
                ct),
            "create Far East night shift").ShiftId;

        // Shared employee EMP-BKW-002 already belongs to Far East; keep statutory contributions NOT_ENROLLED here.
        var farEastEmployees = Expect(await employees.ListAsync(supToken, companyId, isActiveCompanyContext: true, ct: ct), "list Far East employees");
        var shared = farEastEmployees.Single(e => e.EmployeeCode == "EMP-BKW-002");
        await SaveDeductionSettingsAsync(
            deductions, supToken, companyId, shared.EmployeeId,
            sss: (DeductionModes.NotEnrolled, null),
            philHealth: (DeductionModes.NotEnrolled, null),
            pagIbig: (DeductionModes.NotEnrolled, null),
            ct: ct);

        var list = new List<SeededEmployee>
        {
            new(shared.EmployeeId, shared.EmployeeCode, shared.EmployeeName, "MORNING", shared.WorkingDays, shared.DateHired, true)
        };

        (string Code, string Name, string Email, decimal Rate, string ShiftKind, long ShiftId, DateOnly Hired)[] specs =
        [
            ("EMP-FEA-001", "Marco Rivera", "m.rivera@fareast.local", 960m, "MORNING", morningShiftId, PreviousPeriod.Start.AddMonths(-16)),
            ("EMP-FEA-002", "Andrea Torres", "a.torres@fareast.local", 1120m, "MORNING", morningShiftId, PreviousPeriod.Start.AddMonths(-10)),
            ("EMP-FEA-003", "Jerome Ramos", "j.ramos@fareast.local", 890m, "NIGHT", nightShiftId, PreviousPeriod.Start.AddMonths(-8)),
            ("EMP-FEA-004", "Paolo Navarro", "p.navarro@fareast.local", 1040m, "MORNING", morningShiftId, PreviousPeriod.Start.AddDays(-28))
        ];

        foreach (var s in specs)
        {
            var created = Expect(
                await employees.CreateAsync(
                    adminToken,
                    new CreateEmployeeRequest(
                        [companyId],
                        s.Code,
                        s.Name,
                        s.Email,
                        "DAILY",
                        s.Rate,
                        "ACTIVE",
                        DateHired: s.Hired,
                        Shift: s.ShiftKind,
                        WorkingDays: "0111110",
                        RestDays: 65,
                        ShiftId: s.ShiftId),
                    ct),
                $"create {s.Code}");
            list.Add(new SeededEmployee(created.EmployeeId, s.Code, s.Name, s.ShiftKind, "0111110", s.Hired, true));
            await SaveDeductionSettingsAsync(deductions, supToken, companyId, created.EmployeeId, ct: ct);
        }

        ExpectOk(
            await config.SaveItemAsync(
                supToken, companyId,
                new SaveItemRequest(null, "Rice Allowance", true, "EVERY_PERIOD", "FIXED", 600m, "ALL", false, null, []),
                ct: ct),
            "save Far East rice allowance");
        ExpectOk(
            await loans.CreateAsync(
                supToken, companyId,
                new CreateLoanRequest(list[1].EmployeeId, PayrollItemCodes.Loan, "Company Bike Loan", 6000m, 500m, false),
                ct),
            "create Far East loan");

        await SeedCutoffAttendanceAsync(companyId, list, PreviousPeriod, new HashSet<DateOnly>(), today, includeProjectedTail: false, clock.GetUtcNow(), seedOffset: 4, ct);
        await AdvanceClockAsync(clock, AtLocal(PreviousPeriod.End, 17, 0), ct);
        await ApproveAndReleaseAsync(runs, supToken, companyId, PreviousPeriod, ct);

        // Current cutoff is approved (not released) so draft payslips are immediately viewable and releasable.
        await AdvanceClockAsync(clock, DateTimeOffset.Now, ct);
        await SeedCutoffAttendanceAsync(companyId, list, CurrentPeriod, new HashSet<DateOnly>(), today, includeProjectedTail: false, clock.GetUtcNow(), seedOffset: 5, ct);
        PayrollSheet currentOpen = Expect(await runs.GetAsync(supToken, companyId, CurrentPeriod.Start, ct), "get Far East current payroll");
        ExpectOk(await runs.ApproveAsync(supToken, companyId, CurrentPeriod.Start, warningsConfirmed: true, shown: currentOpen, ct), "approve Far East current payroll");
    }

    private async Task SeedHospitalityAsync(
        string adminToken,
        string supToken,
        DateOnly today,
        MutableClock clock,
        EmployeeService employees,
        ShiftService shifts,
        PayrollConfigurationService config,
        LoanService loans,
        EmployeeDeductionSettingsService deductions,
        PayrollRunService runs,
        CancellationToken ct)
    {
        await AdvanceClockAsync(clock, AtLocal(PreviousPeriod.Start, 9, 0), ct);
        long companyId = HospitalityCompanyId;

        var existingShifts = Expect(await shifts.ListAsync(supToken, companyId, ct), "list Hospitality shifts");
        long frontAmId = existingShifts[0].ShiftId;
        ExpectOk(
            await shifts.SaveAsync(
                supToken,
                companyId,
                new SaveShiftRequest(frontAmId, "Front Desk AM", new ShiftTimes(6 * 60, 15 * 60, 11 * 60, 60)),
                ct),
            "rename Hospitality AM shift");
        long frontPmId = Expect(
            await shifts.SaveAsync(
                supToken,
                companyId,
                new SaveShiftRequest(null, "Front Desk PM", new ShiftTimes(14 * 60, 23 * 60, 18 * 60, 60)),
                ct),
            "create Hospitality PM shift").ShiftId;

        (string Code, string Name, string Email, decimal Rate, string ShiftKind, long ShiftId, DateOnly Hired)[] specs =
        [
            ("EMP-MCH-001", "Grace Bautista", "g.bautista@hospitality.local", 780m, "MORNING", frontAmId, PreviousPeriod.Start.AddMonths(-20)),
            ("EMP-MCH-002", "Miguel Aquino", "m.aquino@hospitality.local", 740m, "MID", frontPmId, PreviousPeriod.Start.AddMonths(-12)),
            ("EMP-MCH-003", "Sofia Del Rosario", "s.delrosario@hospitality.local", 820m, "MORNING", frontAmId, PreviousPeriod.Start.AddMonths(-15)),
            ("EMP-MCH-004", "Carlo Soriano", "c.soriano@hospitality.local", 710m, "MID", frontPmId, PreviousPeriod.Start.AddDays(-18))
        ];

        var list = new List<SeededEmployee>();
        foreach (var s in specs)
        {
            var created = Expect(
                await employees.CreateAsync(
                    adminToken,
                    new CreateEmployeeRequest(
                        [companyId],
                        s.Code,
                        s.Name,
                        s.Email,
                        "DAILY",
                        s.Rate,
                        "ACTIVE",
                        DateHired: s.Hired,
                        Shift: "MORNING",
                        WorkingDays: "0111110",
                        RestDays: 65,
                        ShiftId: s.ShiftId),
                    ct),
                $"create {s.Code}");
            list.Add(new SeededEmployee(created.EmployeeId, s.Code, s.Name, s.ShiftKind, "0111110", s.Hired, true));
            await SaveDeductionSettingsAsync(deductions, supToken, companyId, created.EmployeeId, ct: ct);
        }

        DateOnly holiday = PickHolidayInPeriod(CurrentPeriod, 5);
        ExpectOk(await config.SaveHolidayAsync(supToken, companyId, holiday, "Hospitality Founding Day", HolidayType.Special, ct: ct), "save Hospitality holiday");
        ExpectOk(
            await loans.CreateAsync(
                supToken, companyId,
                new CreateLoanRequest(list[0].EmployeeId, PayrollItemCodes.CashAdvance, "Uniform Cash Advance", 2000m, 500m, false),
                ct),
            "create Hospitality CA");

        await SeedCutoffAttendanceAsync(companyId, list, PreviousPeriod, new HashSet<DateOnly>(), today, includeProjectedTail: false, clock.GetUtcNow(), seedOffset: 6, ct);
        await AdvanceClockAsync(clock, AtLocal(PreviousPeriod.End, 17, 0), ct);
        await ApproveAndReleaseAsync(runs, supToken, companyId, PreviousPeriod, ct);

        await AdvanceClockAsync(clock, DateTimeOffset.Now, ct);
        await SeedCutoffAttendanceAsync(companyId, list, CurrentPeriod, new HashSet<DateOnly> { holiday }, today, includeProjectedTail: false, clock.GetUtcNow(), seedOffset: 7, ct);
    }

    private static async Task SaveDeductionSettingsAsync(
        EmployeeDeductionSettingsService service,
        string supToken,
        long companyId,
        long employeeId,
        (string Mode, decimal? Amount)? sss = null,
        (string Mode, decimal? Amount)? philHealth = null,
        (string Mode, decimal? Amount)? pagIbig = null,
        (string Mode, decimal? Amount)? tax = null,
        CancellationToken ct = default)
    {
        var current = Expect(await service.GetAsync(supToken, companyId, employeeId, ct), $"get deduction settings for {employeeId}");
        DeductionSettingInput InputFor(string type, (string Mode, decimal? Amount)? overrideValue)
        {
            var existing = current.Single(d => d.Type == type);
            (string mode, decimal? amount) = overrideValue ?? (DeductionModes.CompanyRate, null);
            return new DeductionSettingInput(type, mode, amount, existing.UpdatedAt);
        }

        ExpectOk(
            await service.SaveAsync(
                supToken,
                companyId,
                employeeId,
                [
                    InputFor(DeductionTypes.Sss, sss),
                    InputFor(DeductionTypes.PhilHealth, philHealth),
                    InputFor(DeductionTypes.PagIbig, pagIbig),
                    InputFor(DeductionTypes.Tax, tax)
                ],
                ct),
            $"save deduction settings for {employeeId}");
    }

    private static async Task<PayrollSheet> ApproveAndReleaseAsync(
        PayrollRunService runs,
        string supToken,
        long companyId,
        PayrollPeriod period,
        CancellationToken ct)
    {
        PayrollSheet open = Expect(await runs.GetAsync(supToken, companyId, period.Start, ct), $"get payroll {period.Label}");
        PayrollSheet approved = Expect(
            await runs.ApproveAsync(supToken, companyId, period.Start, warningsConfirmed: true, shown: open, ct),
            $"approve payroll {period.Label}");
        ExpectOk(await runs.ReleaseAsync(supToken, companyId, period.Start, ct), $"release payroll {period.Label}");
        return approved with { State = PayrollState.Released };
    }

    private async Task SeedCutoffAttendanceAsync(
        long companyId,
        IReadOnlyList<SeededEmployee> staff,
        PayrollPeriod period,
        IReadOnlySet<DateOnly> holidays,
        DateOnly today,
        bool includeProjectedTail,
        DateTimeOffset timestamp,
        int seedOffset,
        CancellationToken ct)
    {
        await using var db = CreateDbContext();
        bool isCurrent = period.Start == CurrentPeriod.Start;
        DateOnly cutoffEnd = isCurrent && !includeProjectedTail && today < period.End && today >= period.Start
            ? today
            : period.End;

        int empIndex = 0;
        foreach (var emp in staff)
        {
            empIndex++;
            if (!emp.IsActive)
            {
                continue;
            }

            int daySeq = 0;
            for (DateOnly d = period.Start; d <= period.End; d = d.AddDays(1))
            {
                if (d < emp.DateHired)
                {
                    continue;
                }

                bool isRestDay = AttendanceUnconfirmedHelper.IsRestDay(emp.WorkingDays, d);
                if (isRestDay || holidays.Contains(d))
                {
                    continue;
                }

                if (isCurrent && !includeProjectedTail && d > cutoffEnd)
                {
                    continue;
                }

                daySeq++;
                bool isProjected = isCurrent && includeProjectedTail && d > today && d >= period.End.AddDays(-1);
                if (isCurrent && includeProjectedTail && d > today && !isProjected)
                {
                    continue;
                }

                int pattern = (empIndex * 7 + daySeq + seedOffset) % 13;
                if (isProjected)
                {
                    db.AttendanceRecords.Add(new AttendanceEntity
                    {
                        EmployeeId = emp.EmployeeId,
                        CompanyId = companyId,
                        AttendanceDate = d,
                        AttendanceStatus = "PRESENT",
                        IsProjected = true,
                        DaysWorked = 1m,
                        ScheduledMinutes = 480,
                        Remarks = "Projected attendance pending final biometric upload",
                        CreatedAt = timestamp,
                        UpdatedAt = timestamp
                    });
                    continue;
                }

                if (pattern == 0)
                {
                    db.AttendanceRecords.Add(new AttendanceEntity
                    {
                        EmployeeId = emp.EmployeeId,
                        CompanyId = companyId,
                        AttendanceDate = d,
                        AttendanceStatus = "ABSENT",
                        DaysWorked = 0m,
                        ScheduledMinutes = 480,
                        Remarks = "Sick leave (unpaid)",
                        CreatedAt = timestamp,
                        UpdatedAt = timestamp
                    });
                    continue;
                }

                if (pattern == 1)
                {
                    db.AttendanceRecords.Add(new AttendanceEntity
                    {
                        EmployeeId = emp.EmployeeId,
                        CompanyId = companyId,
                        AttendanceDate = d,
                        AttendanceStatus = "HALF_DAY",
                        DaysWorked = 0.5m,
                        ScheduledMinutes = 480,
                        AmIn = emp.ShiftKind == "NIGHT" ? new TimeOnly(22, 0) : emp.ShiftKind == "MID" ? new TimeOnly(13, 0) : new TimeOnly(8, 0),
                        AmOut = emp.ShiftKind == "NIGHT" ? new TimeOnly(2, 0) : emp.ShiftKind == "MID" ? new TimeOnly(17, 0) : new TimeOnly(12, 0),
                        NightMinutes = emp.ShiftKind == "NIGHT" ? 240 : 0,
                        Remarks = "Half day (personal errand)",
                        CreatedAt = timestamp,
                        UpdatedAt = timestamp
                    });
                    continue;
                }

                int lateMinutes = pattern is 2 or 6 ? 15 + (pattern * 3) : 0;
                decimal otHours = pattern is 3 or 8 ? 2m : pattern == 10 ? 1.5m : 0m;
                decimal utHours = pattern == 4 ? 0.5m : 0m;

                TimeOnly amIn;
                TimeOnly amOut;
                TimeOnly pmIn;
                TimeOnly pmOut;
                TimeOnly? otIn = null;
                TimeOnly? otOut = null;
                int nightMinutes = 0;

                if (emp.ShiftKind == "NIGHT")
                {
                    amIn = new TimeOnly(22, lateMinutes);
                    amOut = new TimeOnly(2, 0);
                    pmIn = new TimeOnly(3, 0);
                    pmOut = utHours > 0m ? new TimeOnly(5, 30) : new TimeOnly(6, 0);
                    if (otHours > 0m)
                    {
                        otIn = new TimeOnly(6, 0);
                        otOut = new TimeOnly(6, 0).AddMinutes((int)(otHours * 60));
                    }
                    nightMinutes = 420;
                }
                else if (emp.ShiftKind == "MID")
                {
                    amIn = new TimeOnly(13, lateMinutes);
                    amOut = new TimeOnly(17, 0);
                    pmIn = new TimeOnly(18, 0);
                    pmOut = utHours > 0m ? new TimeOnly(21, 30) : new TimeOnly(22, 0);
                    if (otHours > 0m)
                    {
                        otIn = new TimeOnly(22, 0);
                        otOut = new TimeOnly(22, 0).AddMinutes((int)(otHours * 60));
                    }
                }
                else
                {
                    amIn = new TimeOnly(8, lateMinutes);
                    amOut = new TimeOnly(12, 0);
                    pmIn = new TimeOnly(13, 0);
                    pmOut = utHours > 0m ? new TimeOnly(16, 30) : new TimeOnly(17, 0);
                    if (otHours > 0m)
                    {
                        otIn = new TimeOnly(17, 0);
                        otOut = new TimeOnly(17, 0).AddMinutes((int)(otHours * 60));
                    }
                }

                string? remarks = lateMinutes > 0
                    ? $"Late arrival ({lateMinutes}m)"
                    : otHours > 0m
                        ? $"Approved OT ({otHours:0.#}h)"
                        : utHours > 0m
                            ? "Early out"
                            : null;

                db.AttendanceRecords.Add(new AttendanceEntity
                {
                    EmployeeId = emp.EmployeeId,
                    CompanyId = companyId,
                    AttendanceDate = d,
                    AttendanceStatus = "PRESENT",
                    DaysWorked = 1m,
                    OvertimeHours = otHours,
                    UndertimeHours = utHours,
                    LateMinutes = lateMinutes,
                    NightMinutes = nightMinutes,
                    ScheduledMinutes = 480,
                    AmIn = amIn,
                    AmOut = amOut,
                    PmIn = pmIn,
                    PmOut = pmOut,
                    OtIn = otIn,
                    OtOut = otOut,
                    Remarks = remarks,
                    CreatedAt = timestamp,
                    UpdatedAt = timestamp
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task SeedAttendanceFilesAndAdjustmentAsync(
        long companyId,
        IReadOnlyList<SeededEmployee> staff,
        PayrollSheet prevReleased,
        DateOnly prevHoliday,
        DateOnly today,
        CancellationToken ct)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        byte[] csvBytes = Encoding.UTF8.GetBytes(
            "EmployeeCode,EmployeeName,Date,AmIn,AmOut,PmIn,PmOut,Remarks\n" +
            $"EMP-BKW-001,Bernadette Balagot,{PreviousPeriod.Start:yyyy-MM-dd},08:00,12:00,13:00,17:00,Imported\n" +
            $"EMP-BKW-002,Angelo Reyes,{PreviousPeriod.Start:yyyy-MM-dd},08:05,12:00,13:00,19:00,OT 2h\n");
        var upload = Expect(
            await StorageClient.UploadAdaptiveAsync(companyId, $"bookworld_{PreviousPeriod.Code}_biometrics.csv", csvBytes, ct),
            "upload committed mock CSV");
        string fileHash = Convert.ToHexString(SHA256.HashData(csvBytes)).ToLowerInvariant();

        await using var db = CreateDbContext();
        long supervisorId = await db.Employees
            .Where(e => e.EmployeeEmail == SupervisorEmail)
            .Select(e => e.EmployeeId)
            .SingleAsync(ct);

        PayrollPeriodEntity prevPeriodEntity = await PayrollPeriodStore.GetOrCreateAsync(db, companyId, PreviousPeriod, now, ct);
        PayrollPeriodEntity currPeriodEntity = await PayrollPeriodStore.GetOrCreateAsync(db, companyId, CurrentPeriod, now, ct);

        db.AttendanceFiles.Add(new AttendanceFileEntity
        {
            CompanyId = companyId,
            PayrollPeriodId = prevPeriodEntity.PayrollPeriodId,
            FileName = $"bookworld_{PreviousPeriod.Code}_biometrics.csv",
            FileHash = fileHash,
            OriginalSizeBytes = upload.OriginalSizeBytes,
            StoredSizeBytes = upload.StoredSizeBytes,
            ContentType = upload.ContentType,
            Compression = upload.Compression,
            StorageBucket = upload.Bucket,
            StoragePath = upload.StoragePath,
            ExtractedRowCount = 48,
            SkippedRowCount = 0,
            CommittedRowCount = 48,
            Status = "COMMITTED",
            UploadedBy = supervisorId,
            UploadedAt = now.AddDays(-10),
            CommittedBy = supervisorId,
            CommittedAt = now.AddDays(-10)
        });

        var draftFile = new AttendanceFileEntity
        {
            CompanyId = companyId,
            PayrollPeriodId = currPeriodEntity.PayrollPeriodId,
            FileName = $"bookworld_{CurrentPeriod.Code}_device_export.xlsx",
            FileHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("mock-draft-batch"))).ToLowerInvariant(),
            OriginalSizeBytes = 18432,
            StoredSizeBytes = 7920,
            ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            Compression = "GZIP",
            StorageBucket = LocalMockStorageClient.DefaultBucket,
            StoragePath = $"{companyId}/mock_draft_{CurrentPeriod.Code}.gz",
            ExtractedRowCount = 6,
            SkippedRowCount = 1,
            CommittedRowCount = 0,
            Status = "DRAFT",
            UploadedBy = supervisorId,
            UploadedAt = now.AddHours(-2)
        };
        db.AttendanceFiles.Add(draftFile);
        await db.SaveChangesAsync(ct);

        DateOnly sampleDate = today >= CurrentPeriod.Start && today <= CurrentPeriod.End ? today : CurrentPeriod.Start;
        DateOnly conflictDate = await db.AttendanceRecords
            .Where(a => a.CompanyId == companyId
                && a.EmployeeId == staff[2].EmployeeId
                && a.AttendanceDate >= CurrentPeriod.Start
                && a.AttendanceDate <= CurrentPeriod.End
                && !a.IsProjected)
            .OrderBy(a => a.AttendanceDate)
            .Select(a => a.AttendanceDate)
            .FirstOrDefaultAsync(ct);
        if (conflictDate == default)
        {
            conflictDate = CurrentPeriod.Start;
        }

        // Remove existing attendance on sampleDate for the staged VALID/INCOMPLETE rows so they genuinely
        // represent pending biometric imports ready for review in Import and Clean.
        long[] stagedPendingIds = [staff[0].EmployeeId, staff[1].EmployeeId, staff[4].EmployeeId];
        await db.AttendanceRecords
            .Where(a => a.CompanyId == companyId
                && a.AttendanceDate == sampleDate
                && stagedPendingIds.Contains(a.EmployeeId))
            .ExecuteDeleteAsync(ct);

        draftFile.Imports.Add(new AttendanceImportEntity
        {
            RowNumber = 2,
            SourceSheet = "Logs",
            EmployeeCode = staff[0].Code,
            RawEmployeeName = staff[0].Name,
            AttendanceDate = sampleDate,
            AmIn = new TimeOnly(7, 58),
            AmOut = new TimeOnly(12, 2),
            PmIn = new TimeOnly(12, 59),
            PmOut = new TimeOnly(17, 4),
            DaysWorked = 1m,
            LateMinutes = 0,
            OvertimeHours = 0m,
            UndertimeHours = 0m,
            MatchedEmployeeId = staff[0].EmployeeId,
            Status = "VALID",
            UpdatedAt = now
        });
        draftFile.Imports.Add(new AttendanceImportEntity
        {
            RowNumber = 3,
            SourceSheet = "Logs",
            EmployeeCode = staff[1].Code,
            RawEmployeeName = staff[1].Name,
            AttendanceDate = sampleDate,
            AmIn = new TimeOnly(8, 2),
            AmOut = new TimeOnly(12, 0),
            PmIn = new TimeOnly(13, 0),
            PmOut = new TimeOnly(17, 0),
            OtIn = new TimeOnly(17, 0),
            OtOut = new TimeOnly(19, 0),
            DaysWorked = 1m,
            LateMinutes = 2,
            OvertimeHours = 2m,
            UndertimeHours = 0m,
            MatchedEmployeeId = staff[1].EmployeeId,
            Status = "VALID",
            UpdatedAt = now
        });
        draftFile.Imports.Add(new AttendanceImportEntity
        {
            RowNumber = 4,
            SourceSheet = "Logs",
            EmployeeCode = staff[2].Code,
            RawEmployeeName = staff[2].Name,
            AttendanceDate = conflictDate,
            AmIn = new TimeOnly(8, 0),
            AmOut = new TimeOnly(12, 0),
            PmIn = new TimeOnly(13, 0),
            PmOut = new TimeOnly(18, 30),
            DaysWorked = 1m,
            LateMinutes = 0,
            OvertimeHours = 1.5m,
            UndertimeHours = 0m,
            MatchedEmployeeId = staff[2].EmployeeId,
            Status = "WARNING_CONFLICT",
            ErrorMessage = "Existing attendance record found for this date.",
            UpdatedAt = now
        });
        draftFile.Imports.Add(new AttendanceImportEntity
        {
            RowNumber = 5,
            SourceSheet = "Logs",
            EmployeeCode = staff[4].Code,
            RawEmployeeName = staff[4].Name,
            AttendanceDate = sampleDate,
            AmIn = new TimeOnly(8, 10),
            AmOut = new TimeOnly(12, 0),
            PmIn = new TimeOnly(13, 0),
            PmOut = null,
            DaysWorked = 0.5m,
            LateMinutes = 10,
            OvertimeHours = 0m,
            UndertimeHours = 0m,
            MatchedEmployeeId = staff[4].EmployeeId,
            Status = "WARNING_INCOMPLETE",
            ErrorMessage = "Missing PM Out punch.",
            UpdatedAt = now
        });
        draftFile.Imports.Add(new AttendanceImportEntity
        {
            RowNumber = 6,
            SourceSheet = "Logs",
            EmployeeCode = staff[7].Code,
            RawEmployeeName = staff[7].Name,
            AttendanceDate = sampleDate,
            AmIn = new TimeOnly(8, 0),
            AmOut = new TimeOnly(12, 0),
            PmIn = new TimeOnly(13, 0),
            PmOut = new TimeOnly(17, 0),
            DaysWorked = 1m,
            LateMinutes = 0,
            OvertimeHours = 0m,
            UndertimeHours = 0m,
            MatchedEmployeeId = staff[7].EmployeeId,
            Status = "EXCLUDED",
            IsExcluded = true,
            ErrorMessage = "Manually excluded test row.",
            UpdatedAt = now
        });
        draftFile.Imports.Add(new AttendanceImportEntity
        {
            RowNumber = 7,
            SourceSheet = "Logs",
            EmployeeCode = "EMP-UNKNOWN-99",
            RawEmployeeName = "Unknown Biometric ID",
            AttendanceDate = sampleDate,
            AmIn = new TimeOnly(8, 0),
            AmOut = new TimeOnly(12, 0),
            PmIn = new TimeOnly(13, 0),
            PmOut = new TimeOnly(17, 0),
            DaysWorked = 1m,
            Status = "ERROR",
            ErrorMessage = "No matching employee found in this company.",
            UpdatedAt = now
        });

        // Seed one attendance adjustment referencing a released previous-period payroll detail.
        PayrollRow targetRow = prevReleased.Rows.First(r => r.Employee.DatabaseId == staff[0].EmployeeId && r.DetailId.HasValue);
        AttendanceEntity? sourceAttendance = await db.AttendanceRecords
            .Where(a => a.CompanyId == companyId
                && a.EmployeeId == staff[0].EmployeeId
                && a.AttendanceDate >= PreviousPeriod.Start
                && a.AttendanceDate <= PreviousPeriod.End)
            .OrderBy(a => a.AttendanceDate)
            .FirstOrDefaultAsync(ct);

        if (sourceAttendance is not null)
        {
            var adjustment = new PayrollAdjustmentEntity
            {
                EmployeeId = staff[0].EmployeeId,
                OriginPayrollDetailId = targetRow.DetailId!.Value,
                AdjustmentType = "ATTENDANCE",
                Amount = 312.50m,
                Reason = "Supervisor verified missed 2h overtime punch from prior cutoff",
                Status = "PENDING",
                CreatedBy = supervisorId,
                CreatedAt = now.AddDays(-1),
                UpdatedAt = now.AddDays(-1),
                AttendanceDetail = new AttendanceAdjustmentDetailEntity
                {
                    SourceAttendanceId = sourceAttendance.AttendanceId,
                    AttendanceDate = sourceAttendance.AttendanceDate,
                    OriginalDaysWorked = sourceAttendance.DaysWorked,
                    CorrectedDaysWorked = 1m,
                    OriginalOvertimeHours = sourceAttendance.OvertimeHours,
                    CorrectedOvertimeHours = sourceAttendance.OvertimeHours + 2m,
                    OriginalUndertimeHours = sourceAttendance.UndertimeHours,
                    CorrectedUndertimeHours = 0m,
                    OriginalLateMinutes = sourceAttendance.LateMinutes,
                    CorrectedLateMinutes = sourceAttendance.LateMinutes,
                    OriginalNightMinutes = sourceAttendance.NightMinutes,
                    CorrectedNightMinutes = sourceAttendance.NightMinutes
                }
            };
            db.PayrollAdjustments.Add(adjustment);
        }

        await db.SaveChangesAsync(ct);
    }

    private static DateOnly PickHolidayInPeriod(PayrollPeriod period, int dayOffset)
    {
        DateOnly candidate = period.Start.AddDays(dayOffset);
        if (candidate > period.End)
        {
            candidate = period.End;
        }
        return candidate;
    }
}
