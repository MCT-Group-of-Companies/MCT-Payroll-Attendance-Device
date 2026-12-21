using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Tests;

public class AdminAccessTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _storePath;

    public AdminAccessTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mct-admin-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _storePath = Path.Combine(_tempDir, "admin-access.json");
        SessionContext.Clear();
    }

    public void Dispose()
    {
        SessionContext.Clear();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void DefaultAdminAccount_CanAuthenticate_AndSeedDepartmentsExist()
    {
        var store = new AdminStore(_storePath);

        var admin = store.Authenticate("admin@mct.com", "admin123");

        Assert.NotNull(admin);
        Assert.Equal(UserRole.Admin, admin.Role);
        Assert.Contains("Operations", store.GetDepartmentNames());
        Assert.Contains("HR", store.GetDepartmentNames());
        Assert.Contains("IT", store.GetDepartmentNames());
        Assert.Contains("Finance", store.GetDepartmentNames());
    }

    [Fact]
    public void AdminCanCreateDepartmentAndSupervisor_SupervisorCannot()
    {
        var store = new AdminStore(_storePath);
        var admin = store.Authenticate("admin@mct.com", "admin123")!;

        var dept = store.CreateDepartment(admin, "Engineering", "Software and hardware engineering");
        Assert.Equal("Engineering", dept.Name);

        var supervisor = store.CreateSupervisorAccount(
            admin,
            "Elena Gomez",
            "elena.gomez@mct.com",
            "secret123",
            ["Engineering", "IT"],
            ["Dashboard", "Attendance", "Payroll"]);

        Assert.Equal(UserRole.Supervisor, supervisor.Role);
        Assert.Equal(["Engineering", "IT"], supervisor.Departments);
        Assert.Equal(["Dashboard", "Attendance", "Payroll"], supervisor.AllowedModules);

        var authedSupervisor = store.Authenticate("elena.gomez@mct.com", "secret123");
        Assert.NotNull(authedSupervisor);
        Assert.Equal(supervisor.AccountId, authedSupervisor.AccountId);

        Assert.Throws<UnauthorizedAccessException>(() =>
            store.CreateDepartment(authedSupervisor, "Marketing", "Should fail"));

        Assert.Throws<UnauthorizedAccessException>(() =>
            store.CreateSupervisorAccount(authedSupervisor, "Other", "other@mct.com", "secret123", ["Engineering"]));

        Assert.Throws<UnauthorizedAccessException>(() =>
            store.UpdateSupervisorAccess(authedSupervisor, supervisor.AccountId, ["Engineering"], ["Dashboard"]));

        Assert.Throws<UnauthorizedAccessException>(() =>
            store.CreateDepartment(null, "Legal", "Should fail"));
    }

    [Fact]
    public void SessionContext_ScopesMultiDepartmentSupervisor_AndModuleAccess()
    {
        var store = new AdminStore(_storePath);
        var admin = store.Authenticate("admin@mct.com", "admin123")!;
        var multiDeptSupervisor = store.CreateSupervisorAccount(
            admin,
            "Ops & Finance Lead",
            "opsfin.lead@mct.com",
            "ops1234",
            ["Operations", "Finance"],
            ["Employees", "Payroll"]);

        var employees = EmployeeDirectoryService.CreateDefaultEmployees();
        var attendance = new List<AttendanceRecord>
        {
            new("EMP-2026-001", "BB", "Bernadette Balagot", "Supervisor", "MCT Hotel", DateTime.Today,
                new TimeSpan(7, 55, 0), new TimeSpan(12, 0, 0), new TimeSpan(13, 0, 0), new TimeSpan(17, 0, 0),
                0, 0, 8.0, "Main Lobby", "Early"),
            new("EMP-2026-005", "LC", "Liza Cruz", "Payroll Officer", "MCT Corp", DateTime.Today,
                new TimeSpan(7, 50, 0), new TimeSpan(12, 0, 0), new TimeSpan(13, 0, 0), new TimeSpan(17, 0, 0),
                0, 0, 8.0, "HQ", "Early"),
            new("EMP-2026-003", "MS", "Maria Santos", "HR Specialist", "MCT Corp", DateTime.Today,
                new TimeSpan(8, 10, 0), new TimeSpan(12, 0, 0), new TimeSpan(13, 0, 0), new TimeSpan(17, 0, 0),
                0, 10, 8.0, "HQ", "Late")
        };

        SessionContext.SetCurrentUser(multiDeptSupervisor);

        Assert.False(SessionContext.IsAdmin);
        Assert.True(SessionContext.IsSupervisor);
        Assert.Equal(["Operations", "Finance"], SessionContext.AssignedDepartments);

        // Module permissions
        Assert.False(SessionContext.CanAccessModule("Admin"));
        Assert.False(SessionContext.CanAccessModule("Dashboard"));
        Assert.True(SessionContext.CanAccessModule("Employees"));
        Assert.True(SessionContext.CanAccessModule("Payroll"));
        Assert.False(SessionContext.CanAccessModule("Deductions"));
        Assert.Equal("Employees", SessionContext.GetDefaultAllowedModule());

        // Multi-department employee scoping
        var scopedEmployees = SessionContext.FilterEmployeesForCurrentUser(employees);
        Assert.NotEmpty(scopedEmployees);
        Assert.All(scopedEmployees, e => Assert.Contains(e.Department, new[] { "Operations", "Finance" }));
        Assert.Contains(scopedEmployees, e => e.Department == "Operations");
        Assert.Contains(scopedEmployees, e => e.Department == "Finance");
        Assert.DoesNotContain(scopedEmployees, e => e.Department == "HR");
        Assert.DoesNotContain(scopedEmployees, e => e.Department == "IT");

        // Multi-department attendance scoping
        var scopedAttendance = SessionContext.FilterAttendanceForCurrentUser(attendance, employees);
        Assert.Equal(2, scopedAttendance.Count);
        Assert.Contains(scopedAttendance, r => r.EmployeeId == "EMP-2026-001");
        Assert.Contains(scopedAttendance, r => r.EmployeeId == "EMP-2026-005");
        Assert.DoesNotContain(scopedAttendance, r => r.EmployeeId == "EMP-2026-003");
    }

    [Fact]
    public void AdminCanReconfigureSupervisorDepartmentsAndModules_AndChangesPersist()
    {
        var store = new AdminStore(_storePath);
        var admin = store.Authenticate("admin@mct.com", "admin123")!;
        var sup = store.CreateSupervisorAccount(admin, "HR Lead", "hr.lead@mct.com", "hrpass12", ["HR"]);

        var updated = store.UpdateSupervisorAccess(
            admin,
            sup.AccountId,
            ["HR", "IT"],
            ["Dashboard", "Attendance", "Payslips"]);

        Assert.Equal(["HR", "IT"], updated.Departments);
        Assert.Equal(["Dashboard", "Attendance", "Payslips"], updated.AllowedModules);

        var reloaded = new AdminStore(_storePath);
        var authed = reloaded.Authenticate("hr.lead@mct.com", "hrpass12");
        Assert.NotNull(authed);
        Assert.Equal(["HR", "IT"], authed.Departments);
        Assert.Equal(["Dashboard", "Attendance", "Payslips"], authed.AllowedModules);

        store.SetAccountActive(admin, sup.AccountId, false);
        Assert.Null(store.Authenticate("hr.lead@mct.com", "hrpass12"));
    }
}
