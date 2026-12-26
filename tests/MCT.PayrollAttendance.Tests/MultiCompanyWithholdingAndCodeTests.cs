using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Forms.Validation;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Admin;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Email;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Utils;

namespace MCT.PayrollAttendance.Tests;

public class MultiCompanyWithholdingAndCodeTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<PayrollDbContext> _dbOptions;
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero));
    private readonly FakeSupabaseAuthClient _supabaseAuth = new();
    private readonly FakeEmailService _emailService = new();
    private readonly AuthorizationService _authzService;
    private readonly AuthenticationService _authService;
    private readonly CompanyService _companyService;
    private readonly UserAccountService _userService;
    private readonly EmployeeService _employeeService;

    public MultiCompanyWithholdingAndCodeTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _connection.CreateFunction("btrim", (string? value) => value?.Trim());

        _dbOptions = new DbContextOptionsBuilder<PayrollDbContext>()
            .UseSqlite(_connection)
            .Options;

        using (var db = CreateContext())
        {
            db.Database.EnsureCreated();
        }

        _authzService = new AuthorizationService(CreateContext, timeProvider: _clock);
        _authService = new AuthenticationService(
            new AuthRepository(CreateContext),
            new SessionRepository(CreateContext),
            new AuditLogRepository(CreateContext),
            _clock,
            new AuthSecurityOptions(),
            _supabaseAuth);
        _companyService = new CompanyService(_authzService, CreateContext, _clock, supabaseAuthClient: _supabaseAuth, accessTokenProvider: () => "admin-jwt");
        _userService = new UserAccountService(
            _authzService,
            CreateContext,
            _clock,
            _supabaseAuth,
            () => "admin-jwt",
            _emailService,
            new FixedGenerator("TempPass123!@"));
        _employeeService = new EmployeeService(
            _authzService,
            CreateContext,
            timeProvider: _clock,
            supabaseAuthClient: _supabaseAuth,
            accessTokenProvider: () => "admin-jwt");
    }

    private PayrollDbContext CreateContext() => DbContextFactory.Create(_dbOptions);

    public void Dispose() => _connection.Dispose();

    private async Task<(EmployeeEntity Admin, string Token, long CompanyAId, long CompanyBId)> SeedAdminAndCompaniesAsync()
    {
        Guid authId = _supabaseAuth.Register("admin@mct.local", "AdminPass123!");
        await using var db = CreateContext();
        var compA = new CompanyEntity { CompanyName = "MCT Alpha", IsActive = true, CreatedAt = _clock.GetUtcNow(), UpdatedAt = _clock.GetUtcNow() };
        var compB = new CompanyEntity { CompanyName = "MCT Beta", IsActive = true, CreatedAt = _clock.GetUtcNow(), UpdatedAt = _clock.GetUtcNow() };
        db.Companies.AddRange(compA, compB);
        await db.SaveChangesAsync();

        var admin = new EmployeeEntity
        {
            EmployeeCode = "ADM-001",
            EmployeeName = "Primary Admin",
            EmployeeEmail = "admin@mct.local",
            Status = "ACTIVE",
            Role = AuthRepository.RoleAdmin,
            AuthUserId = authId,
            DateHired = new DateOnly(2026, 1, 1),
            Shift = "MORNING",
            WorkingDays = "0111110",
            CreatedAt = _clock.GetUtcNow(),
            UpdatedAt = _clock.GetUtcNow()
        };
        db.Employees.Add(admin);
        await db.SaveChangesAsync();

        db.EmployeeCompanies.AddRange(
            new EmployeeCompanyEntity { EmployeeId = admin.EmployeeId, CompanyId = compA.CompanyId, CreatedAt = _clock.GetUtcNow() },
            new EmployeeCompanyEntity { EmployeeId = admin.EmployeeId, CompanyId = compB.CompanyId, CreatedAt = _clock.GetUtcNow() });
        await db.SaveChangesAsync();

        var login = await _authService.LoginAsync(new LoginRequest("admin@mct.local", "AdminPass123!"));
        Assert.True(login.Succeeded);
        return (admin, login.SessionToken!, compA.CompanyId, compB.CompanyId);
    }

    private async Task<string> LoginSupervisorAsync(string email)
    {
        var first = await _authService.LoginAsync(new LoginRequest(email, "TempPass123!@"));
        Assert.Equal(AuthFailureReason.MustChangePassword, first.FailureReason);
        var complete = await _authService.CompleteFirstLoginPasswordChangeAsync(
            email,
            first.SupabaseAccessToken!,
            "TempPass123!@",
            "SupPass123!@");
        Assert.True(complete.Succeeded);
        return complete.SessionToken!;
    }

    [Fact]
    public async Task EmployeeCreateEditProfileAndPayslip_SupportsMultiCompanyEditableCodeAndWithholdingTax()
    {
        var (_, adminToken, compA, compB) = await SeedAdminAndCompaniesAsync();

        // Create with auto-generated code, 2 companies, and Withholding Tax = 1500
        var createRes = await _employeeService.CreateAsync(
            adminToken,
            new CreateEmployeeRequest(
                CompanyIds: [compA, compB],
                EmployeeCode: "",
                EmployeeName: "Elena Cruz",
                Email: "elena@mct.local",
                SalaryType: "MONTHLY",
                BasicSalary: 30000m,
                Status: "ACTIVE",
                DateHired: new DateOnly(2026, 12, 1),
                Shift: "MORNING",
                WorkingDays: "0111110",
                HasSss: true,
                SssAmount: 1000m,
                HasWithholdingTax: true,
                WithholdingTaxAmount: 1500m));

        Assert.True(createRes.IsSuccess);
        var created = createRes.Data!;
        Assert.StartsWith("EMP-", created.EmployeeCode);
        Assert.Equal(2, created.AssignedCompanies.Count);
        Assert.Equal("MCT Alpha, MCT Beta", created.CompanyNames);
        Assert.True(created.HasWithholdingTax);
        Assert.Equal(1500m, created.WithholdingTaxAmount);

        // Profile uses explicit WithholdingTaxAmount when HasWithholdingTax is true
        var profileRes = await _employeeService.GetProfileAsync(adminToken, created.EmployeeId);
        Assert.True(profileRes.IsSuccess);
        Assert.Equal(1500m, profileRes.Data!.EstimatedTax);

        // EmployeeDirectoryService uses explicit WithholdingTaxAmount and SssAmount when enabled
        var empRecord = new EmployeeRecord(
            created.EmployeeCode, "EC", created.EmployeeName, created.CompanyNames, "Morning", "Active",
            new DateTime(2026, 12, 1), "elena@mct.local", 30000m, 0m, [false, true, true, true, true, true, false],
            HasSss: true, SssAmount: 1000m, HasWithholdingTax: true, WithholdingTaxAmount: 1500m,
            AssignedCompanies: created.AssignedCompanies, DbEmployeeId: created.EmployeeId);
        Assert.Equal(1000m, EmployeeDirectoryService.GetSssContribution(empRecord));
        Assert.Equal(1500m, EmployeeDirectoryService.GetWithholdingTaxContribution(empRecord));

        // Edit EmployeeCode (trimmed + uppercased) without changing primary key
        var editRes = await _employeeService.UpdateAsync(
            adminToken,
            created.EmployeeId,
            new UpdateEmployeeRequest(
                ActiveCompanyId: compA,
                EmployeeCode: "  emp_custom-09  ",
                EmployeeName: "Elena Cruz",
                Email: "elena@mct.local",
                SalaryType: "MONTHLY",
                BasicSalary: 30000m,
                Status: "ACTIVE",
                CompanyIds: [compA],
                DateHired: new DateOnly(2026, 12, 1),
                Shift: "MORNING",
                WorkingDays: "0111110",
                HasSss: true,
                SssAmount: 1000m,
                HasWithholdingTax: false,
                WithholdingTaxAmount: 999m));

        Assert.True(editRes.IsSuccess);
        Assert.Equal(created.EmployeeId, editRes.Data!.EmployeeId);
        Assert.Equal("EMP_CUSTOM-09", editRes.Data.EmployeeCode);
        Assert.False(editRes.Data.HasWithholdingTax);
        Assert.Equal(0m, editRes.Data.WithholdingTaxAmount);

        // Duplicate code (different casing) returns Conflict
        var dupCodeRes = await _employeeService.CreateAsync(
            adminToken,
            new CreateEmployeeRequest(
                CompanyIds: [compA],
                EmployeeCode: "emp_custom-09",
                EmployeeName: "Other Staff",
                Email: null,
                SalaryType: "MONTHLY",
                BasicSalary: 20000m));
        Assert.False(dupCodeRes.IsSuccess);
        Assert.Equal(ServiceErrorCode.Conflict, dupCodeRes.ErrorCode);

        // UpsertAsync matches by DbEmployeeId even when EmployeeCode changes
        var repo = new EmployeeRepository(CreateContext);
        await repo.UpsertAsync(empRecord with { EmployeeId = "EMP_UPSERT_09", DbEmployeeId = created.EmployeeId });
        var loaded = await repo.GetByCodeAsync("EMP_UPSERT_09");
        Assert.NotNull(loaded);
        Assert.Equal(created.EmployeeId, loaded!.DbEmployeeId);
    }

    [Fact]
    public async Task SupervisorEdit_PreservesNonAssignedCompanies_AndBlocksMultiCompanyDeactivateOrDelete()
    {
        var (_, adminToken, compA, compB) = await SeedAdminAndCompaniesAsync();

        var supRes = await _userService.CreateAsync(adminToken, new CreateUserRequest(
            null, "Sup Alpha", "supa@mct.local", "SUPERVISOR", [compA], IsActive: true, BasicSalary: 30000m));
        Assert.True(supRes.IsSuccess);
        string supToken = await LoginSupervisorAsync("supa@mct.local");

        var emp = (await _employeeService.CreateAsync(adminToken, new CreateEmployeeRequest(
            CompanyIds: [compA, compB],
            EmployeeCode: "",
            EmployeeName: "Shared Worker",
            Email: null,
            SalaryType: "MONTHLY",
            BasicSalary: 24000m))).Data!;

        // Supervisor list only shows their assigned company (compA) so compB does not leak
        var supList = await _employeeService.ListAsync(supToken, compA, isActiveCompanyContext: true);
        Assert.True(supList.IsSuccess);
        var listedEmp = Assert.Single(supList.Data!, e => e.EmployeeId == emp.EmployeeId);
        Assert.Single(listedEmp.AssignedCompanies);
        Assert.Equal(compA, listedEmp.AssignedCompanies[0].CompanyId);

        // Supervisor edit keeping compA preserves compB in DB
        var supEdit = await _employeeService.UpdateAsync(
            supToken,
            emp.EmployeeId,
            new UpdateEmployeeRequest(
                ActiveCompanyId: compA,
                EmployeeCode: emp.EmployeeCode,
                EmployeeName: "Shared Worker Updated",
                Email: null,
                SalaryType: "MONTHLY",
                BasicSalary: 26000m,
                Status: "ACTIVE",
                CompanyIds: [compA],
                DateHired: new DateOnly(2026, 12, 1),
                Shift: "MORNING",
                WorkingDays: "0111110"));
        Assert.True(supEdit.IsSuccess);

        await using (var db = CreateContext())
        {
            var links = await db.EmployeeCompanies
                .Where(ec => ec.EmployeeId == emp.EmployeeId)
                .Select(ec => ec.CompanyId)
                .OrderBy(id => id)
                .ToListAsync();
            Assert.Equal([compA, compB], links);
        }

        // Supervisor cannot deactivate or delete an employee who belongs to compB too
        var deactivateDenied = await _employeeService.SetActiveAsync(supToken, emp.EmployeeId, false, compA);
        Assert.Equal(ServiceErrorCode.Forbidden, deactivateDenied.ErrorCode);

        var deleteDenied = await _employeeService.DeleteAsync(supToken, emp.EmployeeId, compA);
        Assert.Equal(ServiceErrorCode.Forbidden, deleteDenied.ErrorCode);
    }

    [Fact]
    public async Task UserAccountAndReassign_SupportsAdminAndSupervisorPayrollFieldsAndMultiCompany()
    {
        var (_, adminToken, compA, compB) = await SeedAdminAndCompaniesAsync();

        // Create Admin with 2 companies, BasicSalary = 45000, NIGHT shift, Withholding Tax = 2000
        var createAdminRes = await _userService.CreateAsync(adminToken, new CreateUserRequest(
            EmployeeCode: null,
            FullName: "Second Admin",
            Email: "admin2@mct.local",
            Role: "ADMIN",
            AssignedCompanyIds: [compA, compB],
            IsActive: true,
            BasicSalary: 45000m,
            Shift: "NIGHT",
            DateHired: new DateOnly(2026, 11, 15),
            WorkingDays: "0111110",
            HasWithholdingTax: true,
            WithholdingTaxAmount: 2000m));

        Assert.True(createAdminRes.IsSuccess);
        var createdAdmin = createAdminRes.Data!;
        Assert.StartsWith("ADM-", createdAdmin.EmployeeCode);
        Assert.Equal(2, createdAdmin.AssignedCompanies.Count);
        Assert.Equal(45000m, createdAdmin.BasicSalary);
        Assert.Equal("NIGHT", createdAdmin.Shift);
        Assert.True(createdAdmin.HasWithholdingTax);
        Assert.Equal(2000m, createdAdmin.WithholdingTaxAmount);

        // Edit Admin preserves SalaryType and updates EmployeeCode and companies
        var editAdminRes = await _userService.UpdateAsync(adminToken, createdAdmin.EmployeeId, new UpdateUserRequest(
            FullName: "Second Admin Edited",
            Email: "admin2@mct.local",
            Role: "ADMIN",
            AssignedCompanyIds: [compA],
            IsActive: true,
            EmployeeCode: "adm-999",
            BasicSalary: 50000m,
            Shift: "MORNING",
            DateHired: new DateOnly(2026, 11, 15),
            WorkingDays: "0111110",
            HasWithholdingTax: true,
            WithholdingTaxAmount: 2500m));

        Assert.True(editAdminRes.IsSuccess);
        Assert.Equal("ADM-999", editAdminRes.Data!.EmployeeCode);
        Assert.Single(editAdminRes.Data.AssignedCompanies);
        Assert.Equal(50000m, editAdminRes.Data.BasicSalary);

        // Invalid BasicSalary = 0 fails BEFORE Supabase Auth creation
        var badSalaryRes = await _userService.CreateAsync(adminToken, new CreateUserRequest(
            null, "Bad Salary Sup", "badsalary@mct.local", "SUPERVISOR", [compA], IsActive: true, BasicSalary: 0m));
        Assert.False(badSalaryRes.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, badSalaryRes.ErrorCode);
        Assert.False(_supabaseAuth.Exists("badsalary@mct.local"));

        // Reassign ADMIN to both companies via ReassignCompanyAsync
        var reassignAdmin = await _employeeService.ReassignCompanyAsync(adminToken, createdAdmin.EmployeeId, [compA, compB]);
        Assert.True(reassignAdmin.IsSuccess);
        Assert.Equal(2, reassignAdmin.Data!.AssignedCompanies.Count);
    }

    [Fact]
    public async Task CompanyDeactivateAndDelete_EnforcesAdminGuardAndZeroActiveCompanyInactivation()
    {
        var (primaryAdmin, adminToken, compA, compB) = await SeedAdminAndCompaniesAsync();

        // Create second Admin assigned ONLY to compB
        var admin2Res = await _userService.CreateAsync(adminToken, new CreateUserRequest(
            null, "CompB Only Admin", "adminb@mct.local", "ADMIN", [compB], IsActive: true, BasicSalary: 40000m));
        Assert.True(admin2Res.IsSuccess);
        long admin2Id = admin2Res.Data!.EmployeeId;

        // Multi-company employee in compA + compB stays ACTIVE when compA is deactivated
        var multiEmp = (await _employeeService.CreateAsync(adminToken, new CreateEmployeeRequest(
            [compA, compB], "", "Multi Emp", null, "MONTHLY", 25000m))).Data!;
        var singleEmp = (await _employeeService.CreateAsync(adminToken, new CreateEmployeeRequest(
            [compA], "", "Single Emp", null, "MONTHLY", 25000m))).Data!;

        var deactA = await _companyService.SetActiveAsync(adminToken, compA, false);
        Assert.True(deactA.IsSuccess);

        await using (var db = CreateContext())
        {
            Assert.Equal("ACTIVE", (await db.Employees.FindAsync(multiEmp.EmployeeId))!.Status);
            Assert.Equal("INACTIVE", (await db.Employees.FindAsync(singleEmp.EmployeeId))!.Status);
        }

        // Now primaryAdmin has only compB active; deactivating compB would leave acting/last Admin with 0 active companies -> ValidationError
        var deactB = await _companyService.SetActiveAsync(adminToken, compB, false);
        Assert.False(deactB.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, deactB.ErrorCode);

        // Give primaryAdmin a new compC so primaryAdmin stays active; then deleting compB inactivates admin2 (non-last Admin with 0 active companies)
        var compC = (await _companyService.CreateAsync(adminToken, "MCT Gamma")).Data!;
        await _employeeService.ReassignCompanyAsync(adminToken, primaryAdmin.EmployeeId, [compB, compC.CompanyId]);

        var delB = await _companyService.DeleteAsync(adminToken, compB);
        Assert.True(delB.IsSuccess);

        await using (var db = CreateContext())
        {
            Assert.Equal("INACTIVE", (await db.Employees.FindAsync(admin2Id))!.Status);
            Assert.Equal("ACTIVE", (await db.Employees.FindAsync(primaryAdmin.EmployeeId))!.Status);
        }
    }

    // covers: AC-1
    [Fact]
    public async Task WithholdingTax_WhenUnchecked_FallsBackToFormulaInProfileAndPayslip_AndNegativeAmountFailsValidation()
    {
        var (_, adminToken, compA, _) = await SeedAdminAndCompaniesAsync();

        // Negative withholding tax amount when checked fails validation
        var negRes = await _employeeService.CreateAsync(
            adminToken,
            new CreateEmployeeRequest(
                CompanyIds: [compA],
                EmployeeCode: "",
                EmployeeName: "Neg Tax Worker",
                Email: null,
                SalaryType: "MONTHLY",
                BasicSalary: 30000m,
                HasWithholdingTax: true,
                WithholdingTaxAmount: -50m));
        Assert.False(negRes.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, negRes.ErrorCode);

        // Unchecked withholding tax falls back to formula (even if a nonzero amount was passed, it is zeroed)
        var createRes = await _employeeService.CreateAsync(
            adminToken,
            new CreateEmployeeRequest(
                CompanyIds: [compA],
                EmployeeCode: "",
                EmployeeName: "Formula Tax Worker",
                Email: null,
                SalaryType: "MONTHLY",
                BasicSalary: 30000m,
                HasWithholdingTax: false,
                WithholdingTaxAmount: 999m));
        Assert.True(createRes.IsSuccess);
        var created = createRes.Data!;
        Assert.False(created.HasWithholdingTax);
        Assert.Equal(0m, created.WithholdingTaxAmount);

        await using (var db = CreateContext())
        {
            db.TaxBrackets.Add(new TaxBracketEntity
            {
                PayBasis = "MONTHLY",
                BracketFrom = 20833m,
                BracketTo = null,
                BaseTax = 0m,
                Rate = 0.15m,
                EffectiveFrom = new DateOnly(2026, 1, 1),
                CreatedAt = _clock.GetUtcNow(),
                UpdatedAt = _clock.GetUtcNow()
            });
            await db.SaveChangesAsync();
        }

        var profileRes = await _employeeService.GetProfileAsync(adminToken, created.EmployeeId);
        Assert.True(profileRes.IsSuccess);
        // Formula fallback for 30,000 monthly is > 0 (not 0 or 999)
        Assert.True(profileRes.Data!.EstimatedTax > 0m);
        Assert.NotEqual(999m, profileRes.Data.EstimatedTax);
    }

    // covers: AC-2
    [Theory]
    [InlineData("EMP 01")]
    [InlineData("EMP,01")]
    [InlineData("EMP$01")]
    public void EmployeeCode_ValidationRejectsInvalidFormats(string badCode)
    {
        bool ok = EmployeeValidator.TryNormalizeEmployeeCode(badCode, required: true, out _, out string? error);
        Assert.False(ok);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Theory]
    [InlineData("1", "1")]
    [InlineData("a", "A")]
    [InlineData("  7  ", "7")]
    public void EmployeeCode_ValidationAllowsSingleCharacterCodes(string rawCode, string expected)
    {
        bool ok = EmployeeValidator.TryNormalizeEmployeeCode(rawCode, required: true, out string normalized, out string? error);
        Assert.True(ok);
        Assert.Null(error);
        Assert.Equal(expected, normalized);
    }

    // covers: AC-2
    [Fact]
    public async Task EmployeeEdit_RejectsDuplicateCodeOfAnotherEmployee_WithConflict()
    {
        var (_, adminToken, compA, _) = await SeedAdminAndCompaniesAsync();

        var emp1 = (await _employeeService.CreateAsync(adminToken, new CreateEmployeeRequest(
            [compA], "", "Worker One", null, "MONTHLY", 20000m))).Data!;
        var emp2 = (await _employeeService.CreateAsync(adminToken, new CreateEmployeeRequest(
            [compA], "", "Worker Two", null, "MONTHLY", 20000m))).Data!;

        var conflictRes = await _employeeService.UpdateAsync(
            adminToken,
            emp2.EmployeeId,
            new UpdateEmployeeRequest(
                ActiveCompanyId: compA,
                EmployeeCode: emp1.EmployeeCode.ToLowerInvariant(),
                EmployeeName: "Worker Two",
                Email: null,
                SalaryType: "MONTHLY",
                BasicSalary: 20000m,
                Status: "ACTIVE",
                CompanyIds: [compA],
                DateHired: new DateOnly(2026, 12, 1),
                Shift: "MORNING",
                WorkingDays: "0111110"));

        Assert.False(conflictRes.IsSuccess);
        Assert.Equal(ServiceErrorCode.Conflict, conflictRes.ErrorCode);
    }

    // covers: AC-3
    [Fact]
    public async Task EmployeeCreate_AllowsZeroCompaniesOnlyWhenInactive_AndBlocksSupervisorReassign()
    {
        var (_, adminToken, compA, compB) = await SeedAdminAndCompaniesAsync();

        var activeNoCompany = await _employeeService.CreateAsync(
            adminToken,
            new CreateEmployeeRequest([], "", "No Company Active", null, "MONTHLY", 20000m, Status: "ACTIVE"));
        Assert.False(activeNoCompany.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, activeNoCompany.ErrorCode);

        var inactiveNoCompany = await _employeeService.CreateAsync(
            adminToken,
            new CreateEmployeeRequest([], "", "No Company Inactive", null, "MONTHLY", 20000m, Status: "INACTIVE"));
        Assert.True(inactiveNoCompany.IsSuccess);
        Assert.Empty(inactiveNoCompany.Data!.AssignedCompanies);

        var supRes = await _userService.CreateAsync(adminToken, new CreateUserRequest(
            null, "Sup Guard", "supguard@mct.local", "SUPERVISOR", [compA], IsActive: true, BasicSalary: 30000m));
        Assert.True(supRes.IsSuccess);
        string supToken = await LoginSupervisorAsync("supguard@mct.local");

        var emp = (await _employeeService.CreateAsync(
            adminToken,
            new CreateEmployeeRequest([compA], "", "Emp Guard", null, "MONTHLY", 20000m))).Data!;

        var reassignDenied = await _employeeService.ReassignCompanyAsync(supToken, emp.EmployeeId, [compA, compB]);
        Assert.False(reassignDenied.IsSuccess);
        Assert.Equal(ServiceErrorCode.Forbidden, reassignDenied.ErrorCode);
    }

    // covers: AC-4
    [Fact]
    public async Task ReassignCompany_HonorsKeepInactiveForEmployees_AutoReactivatesStaff_AndRejectsEmptyCompanies()
    {
        var (_, adminToken, compA, compB) = await SeedAdminAndCompaniesAsync();

        // Inactive regular employee: KeepInactive = true stays INACTIVE, false reactivates
        var emp = (await _employeeService.CreateAsync(
            adminToken,
            new CreateEmployeeRequest([], "", "Dormant Worker", null, "MONTHLY", 22000m, Status: "INACTIVE"))).Data!;

        var emptyTarget = await _employeeService.ReassignCompanyAsync(adminToken, emp.EmployeeId, []);
        Assert.False(emptyTarget.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, emptyTarget.ErrorCode);

        var keepInactiveRes = await _employeeService.ReassignCompanyAsync(
            adminToken, emp.EmployeeId, [compA], keepInactive: true);
        Assert.True(keepInactiveRes.IsSuccess);
        Assert.Equal("INACTIVE", keepInactiveRes.Data!.Status);

        var reactivateEmpRes = await _employeeService.ReassignCompanyAsync(
            adminToken, emp.EmployeeId, [compA, compB], keepInactive: false);
        Assert.True(reactivateEmpRes.IsSuccess);
        Assert.Equal("ACTIVE", reactivateEmpRes.Data!.Status);

        // Inactive Supervisor auto-reactivates on reassignment even if keepInactive is passed
        var supRes = await _userService.CreateAsync(adminToken, new CreateUserRequest(
            null, "Dormant Sup", "dormantsup@mct.local", "SUPERVISOR", [compA], IsActive: false, BasicSalary: 32000m));
        Assert.True(supRes.IsSuccess);
        var reactivateSup = await _employeeService.ReassignCompanyAsync(
            adminToken, supRes.Data!.EmployeeId, [compB], keepInactive: true);
        Assert.True(reactivateSup.IsSuccess);
        Assert.Equal("ACTIVE", reactivateSup.Data!.Status);
    }

    // covers: AC-5, AC-8
    [Fact]
    public async Task UserAccountService_BlocksNonAdminAccess_AndValidatesEmptyCompaniesBeforeSupabaseAuth()
    {
        var (_, adminToken, compA, _) = await SeedAdminAndCompaniesAsync();

        var emptyCompCreate = await _userService.CreateAsync(adminToken, new CreateUserRequest(
            null, "No Comp Sup", "nocompsup@mct.local", "SUPERVISOR", [], IsActive: true, BasicSalary: 30000m));
        Assert.False(emptyCompCreate.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, emptyCompCreate.ErrorCode);
        Assert.False(_supabaseAuth.Exists("nocompsup@mct.local"));

        var supRes = await _userService.CreateAsync(adminToken, new CreateUserRequest(
            null, "Valid Sup", "validsup@mct.local", "SUPERVISOR", [compA], IsActive: true, BasicSalary: 30000m));
        Assert.True(supRes.IsSuccess);
        string supToken = await LoginSupervisorAsync("validsup@mct.local");

        var listDenied = await _userService.ListAsync(supToken);
        Assert.False(listDenied.IsSuccess);
        Assert.Equal(ServiceErrorCode.Forbidden, listDenied.ErrorCode);

        var createDenied = await _userService.CreateAsync(supToken, new CreateUserRequest(
            null, "Unauthorized", "unauth@mct.local", "SUPERVISOR", [compA], IsActive: true, BasicSalary: 30000m));
        Assert.False(createDenied.IsSuccess);
        Assert.Equal(ServiceErrorCode.Forbidden, createDenied.ErrorCode);
    }

    // covers: AC-7
    [Fact]
    public async Task CompanyDeactivate_WhenNonLastAdminLosesLastCompany_RevokesAuthSessions()
    {
        var (_, adminToken, compA, compB) = await SeedAdminAndCompaniesAsync();

        var admin2Res = await _userService.CreateAsync(adminToken, new CreateUserRequest(
            null, "Session Admin", "sessionadmin@mct.local", "ADMIN", [compB], IsActive: true, BasicSalary: 40000m));
        Assert.True(admin2Res.IsSuccess);
        long admin2Id = admin2Res.Data!.EmployeeId;

        string admin2Token = await LoginSupervisorAsync("sessionadmin@mct.local");
        Assert.False(string.IsNullOrWhiteSpace(admin2Token));

        // Deactivate compB: primaryAdmin still has compA, admin2 loses their only active company
        var deactB = await _companyService.SetActiveAsync(adminToken, compB, false);
        Assert.True(deactB.IsSuccess);

        await using var db = CreateContext();
        var admin2 = await db.Employees.FindAsync(admin2Id);
        Assert.Equal("INACTIVE", admin2!.Status);

        var openSessions = await db.AuthSessions
            .Where(s => s.EmployeeId == admin2Id && s.RevokedAt == null)
            .CountAsync();
        Assert.Equal(0, openSessions);
    }

    [Fact]
    public void AddEmployeeModal_WhenLockedForSupervisor_KeepsActiveCompanyCheckedAndDisabled()
    {
        UiThread.Run(() =>
        {
            var activeCompany = new AssignedCompanyInfo(10, "MCT Alpha");
            using var modal = new AddEmployeeModal(
                "EMP-2026-001",
                existingEmployee: null,
                availableCompanies: [activeCompany],
                lockCompany: true,
                activeCompanyId: 10);

            var checkedList = FindCheckedListBox(modal);
            Assert.NotNull(checkedList);
            Assert.False(checkedList!.Enabled);
            Assert.Single(checkedList.Items);
            Assert.True(checkedList.GetItemChecked(0));
        });
    }

    [Fact]
    public async Task Supervisor_CanAddEditDeleteOnlyWithinActiveCompany_AndCannotChangeAssignedCompanies()
    {
        var (_, adminToken, compA, compB) = await SeedAdminAndCompaniesAsync();

        var supRes = await _userService.CreateAsync(adminToken, new CreateUserRequest(
            null, "Multi Sup", "multisup@mct.local", "SUPERVISOR", [compA, compB], IsActive: true, BasicSalary: 30000m));
        Assert.True(supRes.IsSuccess);
        string supToken = await LoginSupervisorAsync("multisup@mct.local");

        // Supervisor can add an employee in active company compA
        var addedInA = await _employeeService.CreateAsync(supToken, new CreateEmployeeRequest(
            CompanyIds: [compA],
            EmployeeCode: "",
            EmployeeName: "Alpha Worker",
            Email: null,
            SalaryType: "DAILY",
            BasicSalary: 800m));
        Assert.True(addedInA.IsSuccess);
        long empAId = addedInA.Data!.EmployeeId;

        // Supervisor cannot add an employee to multiple companies at once
        var addMultiDenied = await _employeeService.CreateAsync(supToken, new CreateEmployeeRequest(
            CompanyIds: [compA, compB],
            EmployeeCode: "",
            EmployeeName: "Multi Worker",
            Email: null,
            SalaryType: "DAILY",
            BasicSalary: 800m));
        Assert.False(addMultiDenied.IsSuccess);
        Assert.Equal(ServiceErrorCode.Forbidden, addMultiDenied.ErrorCode);

        // Employee in compB only
        var empB = (await _employeeService.CreateAsync(adminToken, new CreateEmployeeRequest(
            CompanyIds: [compB],
            EmployeeCode: "",
            EmployeeName: "Beta Worker",
            Email: null,
            SalaryType: "DAILY",
            BasicSalary: 800m))).Data!;

        // Supervisor with active company compA cannot edit or delete employee in compB
        var editOtherCompanyDenied = await _employeeService.UpdateAsync(supToken, empB.EmployeeId, new UpdateEmployeeRequest(
            ActiveCompanyId: compA,
            EmployeeCode: empB.EmployeeCode,
            EmployeeName: "Beta Worker Edited",
            Email: null,
            SalaryType: "DAILY",
            BasicSalary: 900m,
            Status: "ACTIVE",
            CompanyIds: [compA],
            DateHired: new DateOnly(2026, 12, 1),
            Shift: "MORNING",
            WorkingDays: "0111110"));
        Assert.Equal(ServiceErrorCode.Forbidden, editOtherCompanyDenied.ErrorCode);

        var deleteOtherCompanyDenied = await _employeeService.DeleteAsync(supToken, empB.EmployeeId, compA);
        Assert.Equal(ServiceErrorCode.Forbidden, deleteOtherCompanyDenied.ErrorCode);

        // Supervisor editing employee in compA CANNOT check another company (compB) or transfer them
        var addCompBDenied = await _employeeService.UpdateAsync(supToken, empAId, new UpdateEmployeeRequest(
            ActiveCompanyId: compA,
            EmployeeCode: addedInA.Data.EmployeeCode,
            EmployeeName: "Alpha Worker",
            Email: null,
            SalaryType: "DAILY",
            BasicSalary: 850m,
            Status: "ACTIVE",
            CompanyIds: [compA, compB],
            DateHired: new DateOnly(2026, 12, 1),
            Shift: "MORNING",
            WorkingDays: "0111110"));
        Assert.Equal(ServiceErrorCode.Forbidden, addCompBDenied.ErrorCode);

        var transferCompBDenied = await _employeeService.UpdateAsync(supToken, empAId, new UpdateEmployeeRequest(
            ActiveCompanyId: compA,
            EmployeeCode: addedInA.Data.EmployeeCode,
            EmployeeName: "Alpha Worker",
            Email: null,
            SalaryType: "DAILY",
            BasicSalary: 850m,
            Status: "ACTIVE",
            CompanyIds: [compB],
            DateHired: new DateOnly(2026, 12, 1),
            Shift: "MORNING",
            WorkingDays: "0111110"));
        Assert.Equal(ServiceErrorCode.Forbidden, transferCompBDenied.ErrorCode);

        // Supervisor CAN edit employee in compA when keeping compA unchanged
        var editInAOk = await _employeeService.UpdateAsync(supToken, empAId, new UpdateEmployeeRequest(
            ActiveCompanyId: compA,
            EmployeeCode: addedInA.Data.EmployeeCode,
            EmployeeName: "Alpha Worker Updated",
            Email: null,
            SalaryType: "DAILY",
            BasicSalary: 850m,
            Status: "ACTIVE",
            CompanyIds: [compA],
            DateHired: new DateOnly(2026, 12, 1),
            Shift: "MORNING",
            WorkingDays: "0111110"));
        Assert.True(editInAOk.IsSuccess);
        Assert.Equal("Alpha Worker Updated", editInAOk.Data!.EmployeeName);

        // Supervisor CAN delete employee belonging only to compA
        var deleteInAOk = await _employeeService.DeleteAsync(supToken, empAId, compA);
        Assert.True(deleteInAOk.IsSuccess);

        // Shared employee in [compA, compB] cannot be deleted from compA context alone
        var sharedEmp = (await _employeeService.CreateAsync(adminToken, new CreateEmployeeRequest(
            CompanyIds: [compA, compB],
            EmployeeCode: "",
            EmployeeName: "Shared AB Worker",
            Email: null,
            SalaryType: "DAILY",
            BasicSalary: 850m))).Data!;
        var deleteSharedDenied = await _employeeService.DeleteAsync(supToken, sharedEmp.EmployeeId, compA);
        Assert.Equal(ServiceErrorCode.Forbidden, deleteSharedDenied.ErrorCode);
    }

    private static CheckedListBox? FindCheckedListBox(Control root)
    {
        foreach (Control child in root.Controls)
        {
            if (child is CheckedListBox clb)
            {
                return clb;
            }

            var nested = FindCheckedListBox(child);
            if (nested is not null)
            {
                return nested;
            }
        }
        return null;
    }

    private sealed class TestClock(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;
        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private sealed class FixedGenerator(string password) : ISecurePasswordGenerator
    {
        public string Generate() => password;
    }

    private sealed class FakeEmailService : IEmailService
    {
        public bool IsConfigured => true;
        public Task<ServiceResult<bool>> SendAsync(EmailMessage message, CancellationToken ct = default) =>
            Task.FromResult(ServiceResult<bool>.Ok(true));
    }

    private sealed class FakeSupabaseAuthClient : ISupabaseAuthClient
    {
        private readonly Dictionary<string, (Guid AuthUserId, string Password, bool IsActive)> _users = new(StringComparer.OrdinalIgnoreCase);

        public Guid Register(string email, string password)
        {
            var id = Guid.NewGuid();
            _users[email] = (id, password, true);
            return id;
        }

        public bool Exists(string email) => _users.ContainsKey(email);

        public Task<SupabaseSignInResult> SignInWithPasswordAsync(string email, string password, CancellationToken ct = default)
        {
            if (_users.TryGetValue(email, out var entry) && entry.IsActive && entry.Password == password)
            {
                return Task.FromResult(new SupabaseSignInResult(true, entry.AuthUserId, "jwt", null, false));
            }

            return Task.FromResult(SupabaseSignInResult.InvalidCredentials());
        }

        public Task<SupabaseSignInResult> RefreshSessionAsync(string refreshToken, CancellationToken ct = default) =>
            Task.FromResult(SupabaseSignInResult.InvalidCredentials());

        public Task<ServiceResult<bool>> UpdateOwnPasswordAsync(string accessToken, string newPassword, CancellationToken ct = default) =>
            Task.FromResult(ServiceResult<bool>.Ok(true));

        public Task<ServiceResult<bool>> SendPasswordRecoveryAsync(string email, CancellationToken ct = default) =>
            Task.FromResult(ServiceResult<bool>.Ok(true));

        public Task<ServiceResult<Guid>> CreateUserAsync(string adminAccessToken, string email, string password, string role, string fullName, bool isActive = true, CancellationToken ct = default)
        {
            var id = Guid.NewGuid();
            _users[email] = (id, password, isActive);
            return Task.FromResult(ServiceResult<Guid>.Ok(id));
        }

        public Task<ServiceResult<bool>> UpdateUserAsync(string adminAccessToken, Guid authUserId, string? email, string? password, string? role, string? fullName, bool? isActive, CancellationToken ct = default)
        {
            var key = _users.FirstOrDefault(kv => kv.Value.AuthUserId == authUserId).Key;
            if (!string.IsNullOrEmpty(key))
            {
                var entry = _users[key];
                _users[email ?? key] = (authUserId, password ?? entry.Password, isActive ?? entry.IsActive);
            }
            return Task.FromResult(ServiceResult<bool>.Ok(true));
        }

        public Task<ServiceResult<bool>> DeleteUserAsync(string adminAccessToken, Guid authUserId, CancellationToken ct = default)
        {
            var key = _users.FirstOrDefault(kv => kv.Value.AuthUserId == authUserId).Key;
            if (!string.IsNullOrEmpty(key))
            {
                _users.Remove(key);
            }
            return Task.FromResult(ServiceResult<bool>.Ok(true));
        }
    }
}
