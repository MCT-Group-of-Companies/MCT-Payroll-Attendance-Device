using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Admin;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Operations;
using MCT.PayrollAttendance.Utils;

namespace MCT.PayrollAttendance.Tests;

public sealed class RoleBasedAuthorizationTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<PayrollDbContext> _dbOptions;
    private readonly TestClock _clock;
    private readonly AuthRepository _authRepo;
    private readonly SessionRepository _sessionRepo;
    private readonly AuditLogRepository _auditRepo;
    private readonly FakeSupabaseAuthClient _supabaseAuth;
    private readonly FakeEmailService _emailService;
    private readonly FixedPasswordGenerator _passwordGenerator;
    private readonly AuthenticationService _authService;
    private readonly AuthorizationService _authzService;
    private readonly CompanyService _companyService;
    private readonly UserAccountService _userService;
    private readonly EmployeeService _employeeService;
    private readonly AuditLogQueryService _auditQueryService;
    private readonly AttendanceImportService _attendanceService;
    private readonly OperationalAuditService _opsService;

    public RoleBasedAuthorizationTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        _connection.CreateFunction("btrim", (string? value) => value?.Trim());

        _dbOptions = new DbContextOptionsBuilder<PayrollDbContext>()
            .UseSqlite(_connection)
            .Options;

        using (var db = CreateContext())
        {
            db.Database.EnsureCreated();
        }

        _clock = new TestClock(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
        _authRepo = new AuthRepository(CreateContext);
        _sessionRepo = new SessionRepository(CreateContext);
        _auditRepo = new AuditLogRepository(CreateContext);
        _supabaseAuth = new FakeSupabaseAuthClient();
        _emailService = new FakeEmailService();
        _passwordGenerator = new FixedPasswordGenerator("SupPass123!");
        _authService = new AuthenticationService(_authRepo, _sessionRepo, _auditRepo, _clock, new AuthSecurityOptions(), _supabaseAuth);
        _authzService = new AuthorizationService(CreateContext, _auditRepo, _clock);
        _companyService = new CompanyService(_authzService, CreateContext, _clock);
        _userService = new UserAccountService(
            _authzService,
            CreateContext,
            _clock,
            _supabaseAuth,
            () => "fake-admin-jwt",
            _emailService,
            _passwordGenerator);
        _employeeService = new EmployeeService(_authzService, CreateContext, _auditRepo, _clock, _supabaseAuth, () => "fake-admin-jwt");
        _auditQueryService = new AuditLogQueryService(_authzService, CreateContext);
        _attendanceService = new AttendanceImportService(_authzService, CreateContext, _clock);
        _opsService = new OperationalAuditService(_authzService, _auditRepo, _clock);
    }

    private PayrollDbContext CreateContext() => DbContextFactory.Create(_dbOptions);

    public void Dispose() => _connection.Dispose();

    private async Task<(EmployeeEntity Admin, string Token)> SeedAdminAndLoginAsync(
        string email = "admin@mct.local",
        string password = "AdminPassword123!",
        string code = "ADM-001")
    {
        Guid authId = _supabaseAuth.Register(email, password);
        await using var db = CreateContext();
        var admin = new EmployeeEntity
        {
            EmployeeCode = code,
            EmployeeName = "System Admin",
            EmployeeEmail = email,
            Status = "ACTIVE",
            Role = AuthRepository.RoleAdmin,
            AuthUserId = authId,
            CreatedAt = _clock.GetUtcNow(),
            UpdatedAt = _clock.GetUtcNow()
        };
        db.Employees.Add(admin);
        await db.SaveChangesAsync();

        var login = await _authService.LoginAsync(new LoginRequest(email, password));
        Assert.True(login.Succeeded);
        Assert.NotNull(login.SessionToken);
        return (admin, login.SessionToken!);
    }

    [Fact]
    public async Task Login_EnforcesNoCompanyRuleForSupervisors_AllowsCompanylessAdmin_BlocksEmployee()
    {
        var (_, adminToken) = await SeedAdminAndLoginAsync();

        // Create Company A
        var compA = await _companyService.CreateAsync(adminToken, "Alpha Corp");
        Assert.True(compA.IsSuccess);

        // Create active Supervisor with NO assigned companies -> ValidationError
        var supActiveNoComp = await _userService.CreateAsync(adminToken, new CreateUserRequest(
            null, "No Company Sup", "nocomp@mct.local", "SUPERVISOR", [], IsActive: true, BasicSalary: 25000m));
        Assert.False(supActiveNoComp.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, supActiveNoComp.ErrorCode);

        // Create inactive Supervisor with NO assigned companies -> created INACTIVE, cannot log in
        var supNoComp = await _userService.CreateAsync(adminToken, new CreateUserRequest(
            null, "No Company Sup", "nocomp@mct.local", "SUPERVISOR", [], IsActive: false, BasicSalary: 25000m));
        Assert.True(supNoComp.IsSuccess);
        Assert.Equal("INACTIVE", supNoComp.Data!.Status);
        Assert.StartsWith("SUP-", supNoComp.Data.EmployeeCode);

        var failedSupLogin = await _authService.LoginAsync(new LoginRequest("nocomp@mct.local", "SupPass123!"));
        Assert.False(failedSupLogin.Succeeded);
        Assert.Equal(AuthenticationService.InvalidCredentialsMessage, failedSupLogin.Message);

        // Create Supervisor with Company A -> ACTIVE, completes first-login password setup, then gets AssignedCompanies
        var supWithComp = await _userService.CreateAsync(adminToken, new CreateUserRequest(
            null, "Alpha Sup", "alpha@mct.local", "SUPERVISOR", [compA.Data!.CompanyId], IsActive: true, BasicSalary: 25000m));
        Assert.True(supWithComp.IsSuccess);
        Assert.Equal("ACTIVE", supWithComp.Data!.Status);

        var okSupLogin = await LoginSupervisorAsync("alpha@mct.local");
        Assert.True(okSupLogin.Succeeded);
        Assert.Single(okSupLogin.User!.AssignedCompanies!);
        Assert.Equal("Alpha Corp", okSupLogin.User.AssignedCompanies![0].CompanyName);

        // Regular EMPLOYEE cannot log in
        var empRes = await _employeeService.CreateAsync(adminToken, new CreateEmployeeRequest(
            [compA.Data.CompanyId], "EMP-001", "Regular Worker", "worker@mct.local", "DAILY", 1000m));
        Assert.True(empRes.IsSuccess);

        var empLogin = await _authService.LoginAsync(new LoginRequest("worker@mct.local", "Anything123!"));
        Assert.False(empLogin.Succeeded);
    }

    [Fact]
    public async Task AuthorizationService_EnforcesStrictRoleSeparationAndWritesAccessDeniedAudit()
    {
        var (_, adminToken) = await SeedAdminAndLoginAsync();
        var compA = (await _companyService.CreateAsync(adminToken, "Company A")).Data!;
        var compB = (await _companyService.CreateAsync(adminToken, "Company B")).Data!;

        await _userService.CreateAsync(adminToken, new CreateUserRequest(
            "SUP-001", "Sup A", "supa@mct.local", "SUPERVISOR", [compA.CompanyId], BasicSalary: 25000m));
        var supToken = (await LoginSupervisorAsync("supa@mct.local")).SessionToken!;

        // UI module visibility matrix
        Assert.True(_authzService.CanAccessModule("ADMIN", "Admin"));
        Assert.True(_authzService.CanAccessModule("ADMIN", "Employees"));
        Assert.False(_authzService.CanAccessModule("ADMIN", "Dashboard"));
        Assert.False(_authzService.CanAccessModule("ADMIN", "Payroll"));
        Assert.Equal("Admin", _authzService.GetDefaultModule("ADMIN"));

        Assert.False(_authzService.CanAccessModule("SUPERVISOR", "Admin"));
        Assert.True(_authzService.CanAccessModule("SUPERVISOR", "Dashboard"));
        Assert.True(_authzService.CanAccessModule("SUPERVISOR", "Employees"));
        Assert.True(_authzService.CanAccessModule("SUPERVISOR", "Attendance"));
        Assert.True(_authzService.CanAccessModule("SUPERVISOR", "Payroll"));
        Assert.Equal("Dashboard", _authzService.GetDefaultModule("SUPERVISOR"));

        // Admin denied operational permissions
        var adminPayroll = await _authzService.AuthorizeAsync(adminToken, Permission.ManagePayroll, compA.CompanyId);
        Assert.Equal(AuthorizationOutcome.Denied, adminPayroll.Outcome);

        // Supervisor denied Admin permissions and cross-company access
        var supAdmin = await _authzService.AuthorizeAsync(supToken, Permission.ManageCompanies);
        Assert.Equal(AuthorizationOutcome.Denied, supAdmin.Outcome);

        var supCrossCompany = await _authzService.AuthorizeAsync(supToken, Permission.ManagePayroll, compB.CompanyId);
        Assert.Equal(AuthorizationOutcome.Denied, supCrossCompany.Outcome);

        // Verify ACCESS_DENIED audit logs written
        var logs = await _auditQueryService.QueryAsync(adminToken, new AuditLogQueryFilter(Module: "AUTHZ", Action: "ACCESS_DENIED"));
        Assert.True(logs.IsSuccess);
        Assert.Equal(3, logs.Data!.TotalCount);
        Assert.All(logs.Data.Items, item => Assert.Equal("authorization", item.TableName));
    }

    [Fact]
    public async Task CompanyDelete_CascadesInactivation_PreservesResignedTerminated_AndInvalidatesOrSwitchesSupervisor()
    {
        var (_, adminToken) = await SeedAdminAndLoginAsync();
        var compA = (await _companyService.CreateAsync(adminToken, "Company A")).Data!;
        var compB = (await _companyService.CreateAsync(adminToken, "Company B")).Data!;

        // Supervisor 1 has only Company A; Supervisor 2 has both Company A and Company B
        var sup1 = (await _userService.CreateAsync(adminToken, new CreateUserRequest(
            "SUP-001", "Sup One", "sup1@mct.local", "SUPERVISOR", [compA.CompanyId], BasicSalary: 25000m))).Data!;
        var sup2 = (await _userService.CreateAsync(adminToken, new CreateUserRequest(
            "SUP-002", "Sup Two", "sup2@mct.local", "SUPERVISOR", [compA.CompanyId, compB.CompanyId], BasicSalary: 25000m))).Data!;

        var sup1Token = (await LoginSupervisorAsync("sup1@mct.local")).SessionToken!;
        var sup2Token = (await LoginSupervisorAsync("sup2@mct.local")).SessionToken!;

        // Employees in Company A: one ACTIVE, one RESIGNED, one TERMINATED
        var activeEmp = (await _employeeService.CreateAsync(adminToken, new CreateEmployeeRequest(
            [compA.CompanyId], "EMP-A1", "Active Worker", null, "DAILY", 1250m, "ACTIVE"))).Data!;
        var resignedEmp = (await _employeeService.CreateAsync(adminToken, new CreateEmployeeRequest(
            [compA.CompanyId], "EMP-A2", "Resigned Worker", null, "DAILY", 1250m, "RESIGNED"))).Data!;
        var terminatedEmp = (await _employeeService.CreateAsync(adminToken, new CreateEmployeeRequest(
            [compA.CompanyId], "EMP-A3", "Terminated Worker", null, "DAILY", 1250m, "TERMINATED"))).Data!;

        // Delete Company A
        var deleteRes = await _companyService.DeleteAsync(adminToken, compA.CompanyId);
        Assert.True(deleteRes.IsSuccess);
        Assert.Equal(1, deleteRes.Data!.InactivatedEmployeesCount);
        Assert.Equal(1, deleteRes.Data.InactivatedSupervisorsCount);

        await using (var db = CreateContext())
        {
            var dbActive = await db.Employees.SingleAsync(e => e.EmployeeId == activeEmp.EmployeeId);
            var dbResigned = await db.Employees.SingleAsync(e => e.EmployeeId == resignedEmp.EmployeeId);
            var dbTerminated = await db.Employees.SingleAsync(e => e.EmployeeId == terminatedEmp.EmployeeId);
            var dbSup1 = await db.Employees.SingleAsync(e => e.EmployeeId == sup1.EmployeeId);
            var dbSup2 = await db.Employees.SingleAsync(e => e.EmployeeId == sup2.EmployeeId);

            Assert.Equal("INACTIVE", dbActive.Status);
            Assert.Equal("RESIGNED", dbResigned.Status);
            Assert.Equal("TERMINATED", dbTerminated.Status);

            Assert.Equal("INACTIVE", dbSup1.Status);
            Assert.Equal("ACTIVE", dbSup2.Status);
        }

        // Sup 1's next check returns SessionInvalidated (session revoked)
        var sup1Auth = await _authzService.AuthorizeAsync(sup1Token, Permission.ViewDashboard, compA.CompanyId, isActiveCompanyContext: true);
        Assert.Equal(AuthorizationOutcome.SessionInvalidated, sup1Auth.Outcome);

        // Sup 2's next check on deleted Company A returns CompanyRevoked with refreshed AssignedCompanies = [Company B] and NO ACCESS_DENIED log
        var sup2Auth = await _authzService.AuthorizeAsync(sup2Token, Permission.ViewDashboard, compA.CompanyId, isActiveCompanyContext: true);
        Assert.Equal(AuthorizationOutcome.CompanyRevoked, sup2Auth.Outcome);
        Assert.Single(sup2Auth.Actor!.AssignedCompanies);
        Assert.Equal(compB.CompanyId, sup2Auth.Actor.ActiveCompanyId);

        // Admin reassigns the INACTIVE employee to Company B -> automatically reactivated to ACTIVE
        var reassignRes = await _employeeService.ReassignCompanyAsync(adminToken, activeEmp.EmployeeId, [compB.CompanyId]);
        Assert.True(reassignRes.IsSuccess);
        Assert.Equal("ACTIVE", reassignRes.Data!.Status);
        Assert.Single(reassignRes.Data.AssignedCompanies, c => c.CompanyId == compB.CompanyId);

        // Audit logs from deleted Company A are preserved
        var allLogs = await _auditQueryService.QueryAsync(adminToken, new AuditLogQueryFilter(Module: "COMPANY", Action: "DELETE"));
        Assert.True(allLogs.IsSuccess);
        Assert.Single(allLogs.Data!.Items);
    }

    [Fact]
    public async Task AdminSafeguards_BlockSelfAndLastAdminDeleteDeactivateDemote_AndSupervisorEscalation()
    {
        var (admin, adminToken) = await SeedAdminAndLoginAsync();
        var compA = (await _companyService.CreateAsync(adminToken, "Company A")).Data!;

        // Admin cannot deactivate, delete, or demote themselves
        var selfDeactivate = await _userService.SetActiveAsync(adminToken, admin.EmployeeId, false);
        Assert.False(selfDeactivate.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, selfDeactivate.ErrorCode);

        var selfDelete = await _userService.DeleteAsync(adminToken, admin.EmployeeId);
        Assert.False(selfDelete.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, selfDelete.ErrorCode);

        var selfDemote = await _userService.UpdateAsync(adminToken, admin.EmployeeId, new UpdateUserRequest(
            "System Admin", "admin@mct.local", "SUPERVISOR", [compA.CompanyId], true, EmployeeCode: "ADM-001", BasicSalary: 50000m));
        Assert.False(selfDemote.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, selfDemote.ErrorCode);

        // Supervisor cannot promote an employee, set a password, transfer company, or delete a Supervisor
        var sup = (await _userService.CreateAsync(adminToken, new CreateUserRequest(
            "SUP-001", "Sup A", "supa@mct.local", "SUPERVISOR", [compA.CompanyId], BasicSalary: 25000m))).Data!;
        var supToken = (await LoginSupervisorAsync("supa@mct.local")).SessionToken!;

        var emp = (await _employeeService.CreateAsync(supToken, new CreateEmployeeRequest(
            [compA.CompanyId], "EMP-100", "Worker One", null, "DAILY", 900m))).Data!;

        var promoteAttempt = await _employeeService.UpdateAsync(supToken, emp.EmployeeId, new UpdateEmployeeRequest(
            compA.CompanyId, "EMP-100", "Worker One", null, 900m, "ACTIVE",
            RequestedRole: "SUPERVISOR"));
        Assert.False(promoteAttempt.IsSuccess);

        var passwordAttempt = await _employeeService.UpdateAsync(supToken, emp.EmployeeId, new UpdateEmployeeRequest(
            compA.CompanyId, "EMP-100", "Worker One", null, 900m, "ACTIVE",
            RequestedPassword: "HackPassword123!"));
        Assert.False(passwordAttempt.IsSuccess);

        var deleteSupAttempt = await _employeeService.DeleteAsync(supToken, sup.EmployeeId, compA.CompanyId);
        Assert.False(deleteSupAttempt.IsSuccess);
        Assert.Equal(ServiceErrorCode.Forbidden, deleteSupAttempt.ErrorCode);
    }

    [Fact]
    public async Task AttendanceImport_XlsxMixedCompany_ImportsOnlyActiveCompanyEmployeesAndLogsErrors()
    {
        var (_, adminToken) = await SeedAdminAndLoginAsync();
        var compA = (await _companyService.CreateAsync(adminToken, "Company A")).Data!;
        var compB = (await _companyService.CreateAsync(adminToken, "Company B")).Data!;

        await _userService.CreateAsync(adminToken, new CreateUserRequest(
            "SUP-001", "Sup A", "supa@mct.local", "SUPERVISOR", [compA.CompanyId], BasicSalary: 25000m));
        var supToken = (await LoginSupervisorAsync("supa@mct.local")).SessionToken!;

        await _employeeService.CreateAsync(adminToken, new CreateEmployeeRequest([compA.CompanyId], "EMP-A1", "Alice A", null, "DAILY", 1000m, "ACTIVE"));
        await _employeeService.CreateAsync(adminToken, new CreateEmployeeRequest([compA.CompanyId], "EMP-A2", "Bob A", null, "DAILY", 1000m, "ACTIVE"));
        await _employeeService.CreateAsync(adminToken, new CreateEmployeeRequest([compA.CompanyId], "EMP-A3", "Inactive A", null, "DAILY", 1000m, "INACTIVE"));
        await _employeeService.CreateAsync(adminToken, new CreateEmployeeRequest([compB.CompanyId], "EMP-B1", "Charlie B", null, "DAILY", 1000m, "ACTIVE"));

        string tempFile = Path.Combine(Path.GetTempPath(), $"mct_att_mixed_{Guid.NewGuid():N}.xlsx");
        try
        {
            using (var wb = new XLWorkbook())
            {
                var ws = wb.AddWorksheet("Attendance");
                ws.Cell(1, 1).Value = "EmployeeCode";
                ws.Cell(1, 2).Value = "AttendanceDate";
                ws.Cell(1, 3).Value = "DaysWorked";
                ws.Cell(1, 4).Value = "OvertimeHours";
                ws.Cell(1, 5).Value = "Status";

                ws.Cell(2, 1).Value = "EMP-A1"; ws.Cell(2, 2).Value = "2026-12-20"; ws.Cell(2, 3).Value = 1; ws.Cell(2, 4).Value = 1.5; ws.Cell(2, 5).Value = "PRESENT";
                ws.Cell(3, 1).Value = "EMP-A2"; ws.Cell(3, 2).Value = "2026-12-20"; ws.Cell(3, 3).Value = 1; ws.Cell(3, 4).Value = 0;   ws.Cell(3, 5).Value = "PRESENT";
                ws.Cell(4, 1).Value = "EMP-B1"; ws.Cell(4, 2).Value = "2026-12-20"; ws.Cell(4, 3).Value = 1; ws.Cell(4, 4).Value = 0;   ws.Cell(4, 5).Value = "PRESENT";
                ws.Cell(5, 1).Value = "EMP-A3"; ws.Cell(5, 2).Value = "2026-12-20"; ws.Cell(5, 3).Value = 1; ws.Cell(5, 4).Value = 0;   ws.Cell(5, 5).Value = "PRESENT";
                ws.Cell(6, 1).Value = "EMP-UNKNOWN"; ws.Cell(6, 2).Value = "2026-12-20"; ws.Cell(6, 3).Value = 1; ws.Cell(6, 4).Value = 0; ws.Cell(6, 5).Value = "PRESENT";

                wb.SaveAs(tempFile);
            }

            var importRes = await _attendanceService.ImportAsync(supToken, compA.CompanyId, null, tempFile);
            Assert.True(importRes.IsSuccess);
            Assert.Equal(2, importRes.Data!.ImportedCount);
            Assert.Equal(3, importRes.Data.FailedCount);
            Assert.Equal(3, importRes.Data.RowErrors.Count);

            await using var db = CreateContext();
            var committed = await db.AttendanceRecords.ToListAsync();
            Assert.Equal(2, committed.Count);
            Assert.All(committed, a => Assert.Equal(compA.CompanyId, a.CompanyId));

            var errorImports = await db.AttendanceImports.Where(i => i.Status == "ERROR").ToListAsync();
            Assert.Equal(3, errorImports.Count);
            Assert.Contains(errorImports, e => e.EmployeeCode == "EMP-B1" && e.ErrorMessage!.Contains("different company", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(errorImports, e => e.EmployeeCode == "EMP-A3" && e.ErrorMessage!.Contains("INACTIVE", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(errorImports, e => e.EmployeeCode == "EMP-UNKNOWN" && e.ErrorMessage!.Contains("Unknown", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task EmployeeList_IncludesAllRolesForAdmin_AndExcludesAdminForSupervisor()
    {
        var (admin, adminToken) = await SeedAdminAndLoginAsync();
        var compA = (await _companyService.CreateAsync(adminToken, "Company A")).Data!;

        var sup = (await _userService.CreateAsync(adminToken, new CreateUserRequest(
            "SUP-001", "Sup One", "sup1@mct.local", "SUPERVISOR", [compA.CompanyId], BasicSalary: 25000m))).Data!;
        var supLogin = await LoginSupervisorAsync("sup1@mct.local");
        Assert.True(supLogin.Succeeded);

        var emp = (await _employeeService.CreateAsync(adminToken, new CreateEmployeeRequest(
            [compA.CompanyId], "EMP-001", "Regular Worker", null, "MONTHLY", 25000m, "ACTIVE"))).Data!;

        var listRes = await _employeeService.ListAsync(adminToken);
        Assert.True(listRes.IsSuccess);
        Assert.Equal(3, listRes.Data!.Count);
        Assert.Contains(listRes.Data, e => e.EmployeeId == admin.EmployeeId && e.Role == AuthRepository.RoleAdmin);
        Assert.Contains(listRes.Data, e => e.EmployeeId == sup.EmployeeId && e.Role == AuthRepository.RoleSupervisor);
        Assert.Contains(listRes.Data, e => e.EmployeeId == emp.EmployeeId && e.Role == AuthRepository.RoleEmployee);

        var supListRes = await _employeeService.ListAsync(supLogin.SessionToken!, compA.CompanyId, isActiveCompanyContext: true);
        Assert.True(supListRes.IsSuccess);
        Assert.DoesNotContain(supListRes.Data!, e => e.EmployeeId == admin.EmployeeId);
        Assert.DoesNotContain(supListRes.Data!, e => e.EmployeeId == sup.EmployeeId);
        Assert.Single(supListRes.Data!);
        Assert.All(supListRes.Data!, e => Assert.Equal(AuthRepository.RoleEmployee, e.Role));
        Assert.Contains(supListRes.Data!, e => e.EmployeeId == emp.EmployeeId);

        var supViewSupProfile = await _employeeService.GetProfileAsync(supLogin.SessionToken!, sup.EmployeeId, compA.CompanyId);
        Assert.False(supViewSupProfile.IsSuccess);
        Assert.Equal(ServiceErrorCode.Forbidden, supViewSupProfile.ErrorCode);

        var supViewAdminProfile = await _employeeService.GetProfileAsync(supLogin.SessionToken!, admin.EmployeeId, compA.CompanyId);
        Assert.False(supViewAdminProfile.IsSuccess);
        Assert.Equal(ServiceErrorCode.Forbidden, supViewAdminProfile.ErrorCode);

        var supViewEmpProfile = await _employeeService.GetProfileAsync(supLogin.SessionToken!, emp.EmployeeId, compA.CompanyId);
        Assert.True(supViewEmpProfile.IsSuccess);
        Assert.Equal(emp.EmployeeId, supViewEmpProfile.Data!.Employee.EmployeeId);

        var supProfileRes = await _employeeService.GetProfileAsync(adminToken, sup.EmployeeId);
        Assert.True(supProfileRes.IsSuccess);
        Assert.Equal(sup.EmployeeId, supProfileRes.Data!.Employee.EmployeeId);
    }

    [Fact]
    public async Task AdminCanEditToggleReassignAndDeleteSupervisor_WhileAdminRemainsProtected()
    {
        var (admin, adminToken) = await SeedAdminAndLoginAsync();
        var compA = (await _companyService.CreateAsync(adminToken, "Company A")).Data!;
        var compB = (await _companyService.CreateAsync(adminToken, "Company B")).Data!;

        var sup = (await _userService.CreateAsync(adminToken, new CreateUserRequest(
            "SUP-001", "Sup One", "sup1@mct.local", "SUPERVISOR", [compA.CompanyId], BasicSalary: 25000m))).Data!;
        var supLogin = await LoginSupervisorAsync("sup1@mct.local");
        Assert.True(supLogin.Succeeded);
        string supToken = supLogin.SessionToken!;

        // Supervisor cannot edit, toggle, reassign, or delete another/own Supervisor account via EmployeeService
        var supEditAttempt = await _employeeService.UpdateAsync(supToken, sup.EmployeeId, new UpdateEmployeeRequest(
            compA.CompanyId, "SUP-001", "Sup Hacked", "sup1@mct.local", "MONTHLY", 30000m, "ACTIVE"));
        Assert.False(supEditAttempt.IsSuccess);
        Assert.Equal(ServiceErrorCode.Forbidden, supEditAttempt.ErrorCode);

        var supToggleAttempt = await _employeeService.SetActiveAsync(supToken, sup.EmployeeId, false, compA.CompanyId);
        Assert.False(supToggleAttempt.IsSuccess);
        Assert.Equal(ServiceErrorCode.Forbidden, supToggleAttempt.ErrorCode);

        // Admin CAN update an ADMIN's payroll/profile details via EmployeeService, while Admin lifecycle remains protected
        var adminEditAttempt = await _employeeService.UpdateAsync(adminToken, admin.EmployeeId, new UpdateEmployeeRequest(
            null, "ADM-001", "System Admin", "admin@mct.local", "MONTHLY", 50000m, "ACTIVE", CompanyIds: [compA.CompanyId]));
        Assert.True(adminEditAttempt.IsSuccess);
        Assert.Equal(50000m, adminEditAttempt.Data!.BasicSalary);

        var adminDeactivateViaEdit = await _employeeService.UpdateAsync(adminToken, admin.EmployeeId, new UpdateEmployeeRequest(
            null, "ADM-001", "System Admin", "admin@mct.local", "MONTHLY", 50000m, "INACTIVE", CompanyIds: [compA.CompanyId]));
        Assert.False(adminDeactivateViaEdit.IsSuccess);
        Assert.Equal(ServiceErrorCode.Forbidden, adminDeactivateViaEdit.ErrorCode);

        var adminToggleAttempt = await _employeeService.SetActiveAsync(adminToken, admin.EmployeeId, false);
        Assert.False(adminToggleAttempt.IsSuccess);
        Assert.Equal(ServiceErrorCode.Forbidden, adminToggleAttempt.ErrorCode);

        // Admin CAN reassign an ADMIN's companies via ReassignCompanyAsync (AC-4)
        var adminReassignRes = await _employeeService.ReassignCompanyAsync(adminToken, admin.EmployeeId, [compA.CompanyId]);
        Assert.True(adminReassignRes.IsSuccess);
        Assert.Single(adminReassignRes.Data!.AssignedCompanies, c => c.CompanyId == compA.CompanyId);

        var adminDeleteAttempt = await _employeeService.DeleteAsync(adminToken, admin.EmployeeId);
        Assert.False(adminDeleteAttempt.IsSuccess);
        Assert.Equal(ServiceErrorCode.Forbidden, adminDeleteAttempt.ErrorCode);

        // Admin CAN edit a Supervisor via EmployeeService
        var editRes = await _employeeService.UpdateAsync(adminToken, sup.EmployeeId, new UpdateEmployeeRequest(
            compA.CompanyId, "SUP-001", "Sup Updated", "sup1.updated@mct.local", "MONTHLY", 35000m, "ACTIVE", [compA.CompanyId]));
        Assert.True(editRes.IsSuccess);
        Assert.Equal("Sup Updated", editRes.Data!.EmployeeName);
        Assert.Equal("sup1.updated@mct.local", editRes.Data.Email);
        Assert.Equal(35000m, editRes.Data.BasicSalary);

        // Admin CAN deactivate a Supervisor via EmployeeService (revokes active session)
        var deactivateRes = await _employeeService.SetActiveAsync(adminToken, sup.EmployeeId, false, compA.CompanyId);
        Assert.True(deactivateRes.IsSuccess);
        Assert.Equal("INACTIVE", deactivateRes.Data!.Status);

        var supAuthAfterDeactivate = await _authzService.AuthorizeAsync(supToken, Permission.ViewDashboard, compA.CompanyId, isActiveCompanyContext: true);
        Assert.Equal(AuthorizationOutcome.SessionInvalidated, supAuthAfterDeactivate.Outcome);

        // Admin CAN reactivate a Supervisor via EmployeeService
        var reactivateRes = await _employeeService.SetActiveAsync(adminToken, sup.EmployeeId, true, compA.CompanyId);
        Assert.True(reactivateRes.IsSuccess);
        Assert.Equal("ACTIVE", reactivateRes.Data!.Status);

        // Admin CAN reassign a Supervisor to another active company via EmployeeService
        var reassignRes = await _employeeService.ReassignCompanyAsync(adminToken, sup.EmployeeId, [compB.CompanyId]);
        Assert.True(reassignRes.IsSuccess);
        Assert.Single(reassignRes.Data!.AssignedCompanies, c => c.CompanyId == compB.CompanyId);

        await using (var db = CreateContext())
        {
            var links = await db.EmployeeCompanies
                .Where(ec => ec.EmployeeId == sup.EmployeeId)
                .Select(ec => ec.CompanyId)
                .ToListAsync();
            Assert.Single(links);
            Assert.Equal(compB.CompanyId, links[0]);
        }

        // Admin CAN delete a Supervisor via EmployeeService
        var deleteRes = await _employeeService.DeleteAsync(adminToken, sup.EmployeeId, compB.CompanyId);
        Assert.True(deleteRes.IsSuccess);

        await using (var db = CreateContext())
        {
            var deleted = await db.Employees.FirstOrDefaultAsync(e => e.EmployeeId == sup.EmployeeId);
            Assert.Null(deleted);
        }
    }

    private async Task<AuthResult> LoginSupervisorAsync(string email, string tempPassword = "SupPass123!")
    {
        var initial = await _authService.LoginAsync(new LoginRequest(email, tempPassword));
        if (initial.FailureReason == AuthFailureReason.MustChangePassword)
        {
            return await _authService.CompleteFirstLoginPasswordChangeAsync(
                email,
                initial.SupabaseAccessToken!,
                tempPassword,
                "SupChosen123!");
        }
        return initial;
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

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public TestClock(DateTimeOffset initialUtcNow) => _utcNow = initialUtcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }
}
