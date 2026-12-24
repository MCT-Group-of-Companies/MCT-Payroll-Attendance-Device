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

public class EmployeeFormShiftsAndBenefitsTests
{
    private static readonly DateOnly FixedToday = new(2026, 12, 24);

    [Fact]
    public void EmployeeFormValidator_ValidAddInput_NormalizesFieldsAndZeroesUncheckedBenefits()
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
            hasSss: true,
            rawSssAmount: "1125",
            hasPhilHealth: false,
            rawPhilHealthAmount: "625",
            hasPagIbig: false,
            rawPagIbigAmount: "200",
            hasCashBond: true,
            rawCashBondAmount: "500.5",
            hasOthers: true,
            rawOthersAmount: "250",
            hasWithholdingTax: true,
            rawWithholdingTaxAmount: "1500",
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
        Assert.Equal(1125m, result.Input.SssAmount);
        Assert.Equal(0m, result.Input.PhilHealthAmount);
        Assert.Equal(0m, result.Input.PagIbigAmount);
        Assert.Equal(500.5m, result.Input.CashBondAmount);
        Assert.Equal(250m, result.Input.OthersAmount);
        Assert.True(result.Input.HasWithholdingTax);
        Assert.Equal(1500m, result.Input.WithholdingTaxAmount);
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
            hasSss: true,
            rawSssAmount: "-10",
            hasPhilHealth: false,
            rawPhilHealthAmount: "0",
            hasPagIbig: false,
            rawPagIbigAmount: "0",
            hasCashBond: true,
            rawCashBondAmount: "-5",
            hasOthers: false,
            rawOthersAmount: "0",
            hasWithholdingTax: true,
            rawWithholdingTaxAmount: "-1",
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
        Assert.NotNull(result.SssAmountError);
        Assert.NotNull(result.CashBondAmountError);
        Assert.NotNull(result.WithholdingTaxAmountError);
    }

    [Fact]
    public void EmployeeValidator_NormalizesEmailAndZeroesUncheckedBenefits()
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
            WorkingDays: "0111110",
            HasSss: true,
            SssAmount: 1125m,
            HasPhilHealth: false,
            PhilHealthAmount: 625m);

        bool ok = EmployeeValidator.TryValidateCreate(request, FixedToday, out ValidatedEmployeeInput? validated, out string? error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.NotNull(validated);
        Assert.Equal("maria.santos@mct.com", validated!.Email);
        Assert.Equal("NIGHT", validated.Shift);
        Assert.Equal(30000.13m, validated.BasicSalary);
        Assert.Equal(1125m, validated.SssAmount);
        Assert.Equal(0m, validated.PhilHealthAmount);
    }

    [Fact]
    public async Task EmployeeService_CreateUpdateListAndAuth_PersistsShiftsBenefitsAndEnforcesRules()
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

        // 1. Happy path create with Night shift, CashBond, Others, and auto-generated code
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
                WorkingDays: "0111110",
                HasSss: true,
                SssAmount: 1125m,
                HasPhilHealth: true,
                PhilHealthAmount: 625m,
                HasPagIbig: false,
                PagIbigAmount: 200m,
                HasCashBond: true,
                CashBondAmount: 500m,
                HasOthers: true,
                OthersAmount: 250m));

        Assert.True(createRes.IsSuccess);
        Assert.NotNull(createRes.Data);
        Assert.StartsWith("EMP-", createRes.Data!.EmployeeCode);
        Assert.Equal("juan@mct.com", createRes.Data.Email);
        Assert.Equal("NIGHT", createRes.Data.Shift);
        Assert.Equal(1125m, createRes.Data.SssAmount);
        Assert.Equal(625m, createRes.Data.PhilHealthAmount);
        Assert.Equal(0m, createRes.Data.PagIbigAmount);
        Assert.Equal(500m, createRes.Data.CashBondAmount);
        Assert.Equal(250m, createRes.Data.OthersAmount);

        // 2. ListAsync for Admin returns all roles (Admin, Supervisor, and Employee)
        var listRes = await employeeService.ListAsync("admin-token");
        Assert.True(listRes.IsSuccess);
        Assert.Equal(3, listRes.Data!.Count);
        Assert.Contains(listRes.Data, e => e.EmployeeCode == "ADM-001");
        Assert.Contains(listRes.Data, e => e.EmployeeCode == "SUP-001");
        Assert.Contains(listRes.Data, e => e.EmployeeCode == createRes.Data.EmployeeCode);

        // 3. Unchecked benefit reset on update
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
                WorkingDays: "0111110",
                HasSss: true,
                SssAmount: 1125m,
                HasPhilHealth: false,
                PhilHealthAmount: 625m,
                HasCashBond: true,
                CashBondAmount: 500m));

        Assert.True(updateRes.IsSuccess);
        Assert.False(updateRes.Data!.HasPhilHealth);
        Assert.Equal(0m, updateRes.Data.PhilHealthAmount);
        Assert.Equal("MORNING", updateRes.Data.Shift);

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
