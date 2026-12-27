using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Forms.Validation;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Utils;

namespace MCT.PayrollAttendance.Tests;

public class EmployeeFormAndShiftsTests
{
    private static readonly DateOnly FixedToday = new(2026, 12, 24);

    [Fact]
    public void EmployeeFormValidator_ValidAddInput_NormalizesFields()
    {
        var result = EmployeeFormValidator.Validate(
            rawEmployeeCode: "",
            rawFullName: "  Juan Dela Cruz  ",
            rawEmail: "   ",
            selectedCompanyIds: [1],
            selectedShift: "Night",
            selectedStatus: "Active",
            rawBasicSalary: "25000.555",
            dateHired: FixedToday,
            workingDays: [false, true, true, true, true, true, false],
            isEditMode: false,
            requireEmployeeCode: false,
            localTodayOverride: FixedToday);

        Assert.True(result.IsValid);
        Assert.NotNull(result.Input);
        Assert.Equal("Juan Dela Cruz", result.Input!.FullName);
        Assert.Null(result.Input.Email);
        Assert.Equal([1], result.Input.CompanyIds);
        Assert.Equal("Night", result.Input.Shift);
        Assert.Equal(25000.56m, result.Input.BasicSalary);
    }

    [Fact]
    public void EmployeeFormValidator_RejectsInvalidInputs()
    {
        var result = EmployeeFormValidator.Validate(
            rawEmployeeCode: "bad code!",
            rawFullName: "A",
            rawEmail: "not-an-email",
            selectedCompanyIds: [],
            selectedShift: "Graveyard",
            selectedStatus: "Resigned",
            rawBasicSalary: "0",
            dateHired: FixedToday.AddDays(1),
            workingDays: new bool[7],
            isEditMode: false,
            requireEmployeeCode: true,
            localTodayOverride: FixedToday);

        Assert.False(result.IsValid);
        Assert.NotNull(result.EmployeeCodeError);
        Assert.NotNull(result.FullNameError);
        Assert.NotNull(result.EmailError);
        Assert.NotNull(result.CompanyError);
        Assert.NotNull(result.ShiftError);
        Assert.NotNull(result.StatusError);
        Assert.NotNull(result.BasicSalaryError);
        Assert.NotNull(result.DateHiredError);
        Assert.NotNull(result.WorkingDaysError);
    }

    [Fact]
    public void EmployeeValidator_NormalizesEmail()
    {
        var request = new CreateEmployeeRequest(
            CompanyIds: [1],
            EmployeeCode: "",
            EmployeeName: "  Maria Santos  ",
            Email: "  MARIA.SANTOS@MCT.COM  ",
            SalaryType: "MONTHLY",
            BasicSalary: 30000.125m,
            Status: "ACTIVE",
            DateHired: FixedToday,
            Shift: "night",
            WorkingDays: "0111110");

        bool ok = EmployeeValidator.TryValidateCreate(request, FixedToday, out ValidatedEmployeeInput? validated, out string? error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.NotNull(validated);
        Assert.Equal("maria.santos@mct.com", validated!.Email);
        Assert.Equal("NIGHT", validated.Shift);
        Assert.Equal(30000.13m, validated.BasicSalary);
    }

    [Fact]
    public async Task EmployeeService_CreateUpdateListAndAuth_PersistsShiftsAndEnforcesRules()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        conn.CreateFunction("btrim", (string? value) => value?.Trim());

        var options = new DbContextOptionsBuilder<PayrollDbContext>()
            .UseSqlite(conn)
            .Options;

        await using (var setupDb = new PayrollDbContext(options))
        {
            await setupDb.Database.EnsureCreatedAsync();

            var mctCorp = new CompanyEntity { CompanyName = "MCT Corp", IsActive = true };
            var mctHotel = new CompanyEntity { CompanyName = "MCT Hotel", IsActive = true };
            setupDb.Companies.AddRange(mctCorp, mctHotel);
            await setupDb.SaveChangesAsync();

            var admin = new EmployeeEntity
            {
                EmployeeCode = "ADM-001",
                EmployeeName = "System Admin",
                EmployeeEmail = "admin@mct.local",
                Status = "ACTIVE",
                Role = AuthRepository.RoleAdmin,
                DateHired = FixedToday,
                Shift = "MORNING",
                WorkingDays = "0111110"
            };
            var supervisor = new EmployeeEntity
            {
                EmployeeCode = "SUP-001",
                EmployeeName = "Hotel Supervisor",
                EmployeeEmail = "sup@mct.local",
                Status = "ACTIVE",
                Role = AuthRepository.RoleSupervisor,
                DateHired = FixedToday,
                Shift = "MORNING",
                WorkingDays = "0111110"
            };
            setupDb.Employees.AddRange(admin, supervisor);
            await setupDb.SaveChangesAsync();

            setupDb.EmployeeCompanies.AddRange(
                new EmployeeCompanyEntity
                {
                    EmployeeId = admin.EmployeeId,
                    CompanyId = mctCorp.CompanyId
                },
                new EmployeeCompanyEntity
                {
                    EmployeeId = supervisor.EmployeeId,
                    CompanyId = mctHotel.CompanyId
                });

            setupDb.AuthSessions.AddRange(
                new AuthSessionEntity
                {
                    EmployeeId = admin.EmployeeId,
                    TokenHash = TokenGenerator.ComputeSha256Hex("admin-token"),
                    CreatedAt = DateTimeOffset.UtcNow,
                    LastActivityAt = DateTimeOffset.UtcNow,
                    ExpiresAt = DateTimeOffset.UtcNow.AddHours(2)
                },
                new AuthSessionEntity
                {
                    EmployeeId = supervisor.EmployeeId,
                    TokenHash = TokenGenerator.ComputeSha256Hex("sup-token"),
                    CreatedAt = DateTimeOffset.UtcNow,
                    LastActivityAt = DateTimeOffset.UtcNow,
                    ExpiresAt = DateTimeOffset.UtcNow.AddHours(2)
                });
            await setupDb.SaveChangesAsync();
        }

        Func<PayrollDbContext> factory = () => new PayrollDbContext(options);
        var authService = new AuthorizationService(factory);
        var employeeService = new EmployeeService(authService, factory);

        long corpId;
        await using (var readDb = factory())
        {
            corpId = await readDb.Companies.Where(c => c.CompanyName == "MCT Corp").Select(c => c.CompanyId).SingleAsync();
        }

        // 1. Happy path create with Night shift and auto-generated code
        var createRes = await employeeService.CreateAsync(
            "admin-token",
            new CreateEmployeeRequest(
                CompanyIds: [corpId],
                EmployeeCode: "",
                EmployeeName: "Juan Dela Cruz",
                Email: "Juan@MCT.com",
                SalaryType: "MONTHLY",
                BasicSalary: 28000m,
                Status: "ACTIVE",
                DateHired: new DateOnly(2026, 12, 1),
                Shift: "NIGHT",
                WorkingDays: "0111110"));

        Assert.True(createRes.IsSuccess);
        Assert.NotNull(createRes.Data);
        Assert.StartsWith("EMP-", createRes.Data!.EmployeeCode);
        Assert.Equal("juan@mct.com", createRes.Data.Email);
        Assert.Equal("NIGHT", createRes.Data.Shift);

        // 2. ListAsync for Admin returns all roles (Admin, Supervisor, and Employee)
        var listRes = await employeeService.ListAsync("admin-token");
        Assert.True(listRes.IsSuccess);
        Assert.Equal(3, listRes.Data!.Count);
        Assert.Contains(listRes.Data, e => e.EmployeeCode == "ADM-001");
        Assert.Contains(listRes.Data, e => e.EmployeeCode == "SUP-001");
        Assert.Contains(listRes.Data, e => e.EmployeeCode == createRes.Data.EmployeeCode);

        // 3. Shift change on update
        var updateRes = await employeeService.UpdateAsync(
            "admin-token",
            createRes.Data.EmployeeId,
            new UpdateEmployeeRequest(
                ActiveCompanyId: corpId,
                EmployeeCode: createRes.Data.EmployeeCode,
                EmployeeName: "Juan Dela Cruz",
                Email: "juan@mct.com",
                SalaryType: "MONTHLY",
                BasicSalary: 28000m,
                Status: "ACTIVE",
                CompanyIds: [corpId],
                DateHired: new DateOnly(2026, 12, 1),
                Shift: "MORNING",
                WorkingDays: "0111110"));

        Assert.True(updateRes.IsSuccess);
        Assert.Equal("MORNING", updateRes.Data!.Shift);

        // 4. Duplicate email conflict (against Admin or another employee)
        var dupRes = await employeeService.CreateAsync(
            "admin-token",
            new CreateEmployeeRequest(
                CompanyIds: [corpId],
                EmployeeCode: "",
                EmployeeName: "Second Staff",
                Email: "JUAN@MCT.COM",
                SalaryType: "MONTHLY",
                BasicSalary: 20000m));

        Assert.False(dupRes.IsSuccess);
        Assert.Equal(ServiceErrorCode.Conflict, dupRes.ErrorCode);

        // 5. Role scoping: Supervisor denied for unassigned company
        var supDenied = await employeeService.CreateAsync(
            "sup-token",
            new CreateEmployeeRequest(
                CompanyIds: [corpId],
                EmployeeCode: "",
                EmployeeName: "Unauthorized Staff",
                Email: null,
                SalaryType: "MONTHLY",
                BasicSalary: 20000m));

        Assert.False(supDenied.IsSuccess);
        Assert.Equal(ServiceErrorCode.Forbidden, supDenied.ErrorCode);
    }
}
