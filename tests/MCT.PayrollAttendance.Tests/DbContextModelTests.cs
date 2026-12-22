using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;

namespace MCT.PayrollAttendance.Tests;

public class DbContextModelTests
{
    private static PayrollDbContext CreateDesignTimeContext()
    {
        var options = new DbContextOptionsBuilder<PayrollDbContext>()
            .UseNpgsql("Host=localhost;Database=mct_payroll;Username=postgres;Password=test")
            .Options;

        return DbContextFactory.Create(options);
    }

    [Fact]
    public void PayrollDbContext_Builds20EntitySchemaWithMergedEmployees()
    {
        using var db = CreateDesignTimeContext();
        var entityTypes = db.Model.GetEntityTypes().ToList();
        var tableNames = entityTypes.Select(e => e.GetTableName()).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(20, entityTypes.Count);

        // Dropped tables must not exist
        Assert.DoesNotContain("users", tableNames);
        Assert.DoesNotContain("user_companies", tableNames);
        Assert.DoesNotContain("roles", tableNames);
        Assert.DoesNotContain("permissions", tableNames);
        Assert.DoesNotContain("role_permissions", tableNames);

        // Core and merged tables must exist
        Assert.Contains("companies", tableNames);
        Assert.Contains("employees", tableNames);
        Assert.Contains("employee_companies", tableNames);
        Assert.Contains("attendance", tableNames);
        Assert.Contains("payrolls", tableNames);
        Assert.Contains("audit_logs", tableNames);

        // Merged login columns on employees
        var employeesEntity = entityTypes.Single(e => e.GetTableName() == "employees");
        var employeeColumns = employeesEntity.GetProperties().Select(p => p.GetColumnName()).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("role", employeeColumns);
        Assert.Contains("username", employeeColumns);
        Assert.Contains("password_hash", employeeColumns);
        Assert.Contains("last_login_at", employeeColumns);

        // audit_logs renamed user_id -> employee_id
        var auditLogsEntity = entityTypes.Single(e => e.GetTableName() == "audit_logs");
        var auditColumns = auditLogsEntity.GetProperties().Select(p => p.GetColumnName()).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("employee_id", auditColumns);
        Assert.DoesNotContain("user_id", auditColumns);

        // employee_companies composite PK (employee_id, company_id)
        var employeeCompaniesEntity = entityTypes.Single(e => e.GetTableName() == "employee_companies");
        var pkColumns = employeeCompaniesEntity.FindPrimaryKey()!.Properties
            .Select(p => p.GetColumnName())
            .ToArray();
        Assert.Equal(["employee_id", "company_id"], pkColumns);
    }

    [Fact]
    public void PayrollDbContext_All16EmployeeForeignKeysTargetEmployeesWithExpectedDeleteBehaviorsAndNoShadowFks()
    {
        using var db = CreateDesignTimeContext();
        var entityTypes = db.Model.GetEntityTypes().ToList();

        // Zero shadow properties / shadow foreign keys anywhere in the model
        var shadowProperties = entityTypes
            .SelectMany(e => e.GetProperties())
            .Where(p => p.IsShadowProperty())
            .Select(p => $"{p.DeclaringType.ShortName()}.{p.Name}")
            .ToList();
        Assert.Empty(shadowProperties);

        // Verify all 16 foreign keys pointing to employees(employee_id)
        var employeeFks = entityTypes
            .SelectMany(e => e.GetForeignKeys())
            .Where(fk => fk.PrincipalEntityType.GetTableName() == "employees")
            .Select(fk => (
                Table: fk.DeclaringEntityType.GetTableName()!,
                Column: string.Join(",", fk.Properties.Select(p => p.GetColumnName())),
                PrincipalColumn: string.Join(",", fk.PrincipalKey.Properties.Select(p => p.GetColumnName())),
                fk.DeleteBehavior))
            .OrderBy(x => x.Table)
            .ThenBy(x => x.Column)
            .ToList();

        var expectedEmployeeFks = new (string Table, string Column, string PrincipalColumn, DeleteBehavior DeleteBehavior)[]
        {
            ("attendance", "employee_id", "employee_id", DeleteBehavior.Restrict),
            ("attendance", "recorded_by", "employee_id", DeleteBehavior.Restrict),
            ("attendance_files", "uploaded_by", "employee_id", DeleteBehavior.Restrict),
            ("attendance_imports", "matched_employee_id", "employee_id", DeleteBehavior.Restrict),
            ("audit_logs", "employee_id", "employee_id", DeleteBehavior.Restrict),
            ("employee_allowances", "employee_id", "employee_id", DeleteBehavior.Restrict),
            ("employee_companies", "employee_id", "employee_id", DeleteBehavior.Cascade),
            ("employee_deductions", "created_by", "employee_id", DeleteBehavior.Restrict),
            ("employee_deductions", "employee_id", "employee_id", DeleteBehavior.Restrict),
            ("employee_salaries", "employee_id", "employee_id", DeleteBehavior.Restrict),
            ("payroll_adjustments", "created_by", "employee_id", DeleteBehavior.Restrict),
            ("payroll_adjustments", "employee_id", "employee_id", DeleteBehavior.Restrict),
            ("payroll_details", "employee_id", "employee_id", DeleteBehavior.Restrict),
            ("payrolls", "approved_by", "employee_id", DeleteBehavior.Restrict),
            ("payrolls", "created_by", "employee_id", DeleteBehavior.Restrict),
            ("payrolls", "distributed_by", "employee_id", DeleteBehavior.Restrict),
        };

        Assert.Equal(16, employeeFks.Count);
        Assert.Equal(expectedEmployeeFks, employeeFks);

        // Verify non-RESTRICT exceptions across the entire model
        var nonRestrictFks = entityTypes
            .SelectMany(e => e.GetForeignKeys())
            .Where(fk => fk.DeleteBehavior != DeleteBehavior.Restrict)
            .Select(fk => (
                Table: fk.DeclaringEntityType.GetTableName()!,
                Column: string.Join(",", fk.Properties.Select(p => p.GetColumnName())),
                fk.DeleteBehavior))
            .OrderBy(x => x.Table)
            .ThenBy(x => x.Column)
            .ToList();

        Assert.Equal(
            new[]
            {
                ("attendance", "import_id", DeleteBehavior.SetNull),
                ("attendance_imports", "attendance_file_id", DeleteBehavior.Cascade),
                ("employee_companies", "employee_id", DeleteBehavior.Cascade),
            },
            nonRestrictFks);
    }

    [Fact]
    public void PayrollDbContext_EmployeesDeclaresCheckConstraintAndPartialUniqueIndexes()
    {
        using var db = CreateDesignTimeContext();
        var designTimeModel = db.GetService<IDesignTimeModel>().Model;
        var employeesEntity = designTimeModel.FindEntityType(typeof(EmployeeEntity))!;

        var checkConstraints = employeesEntity.GetCheckConstraints().ToList();
        Assert.Contains(checkConstraints, c => c.Name == "ck_employees_role_credentials");

        var usernameIndex = employeesEntity.GetIndexes()
            .Single(i => i.GetDatabaseName() == "ux_employees_username");
        Assert.True(usernameIndex.IsUnique);
        Assert.Equal("username IS NOT NULL", usernameIndex.GetFilter());

        var emailIndex = employeesEntity.GetIndexes()
            .Single(i => i.GetDatabaseName() == "ux_employees_email");
        Assert.True(emailIndex.IsUnique);
        Assert.Equal("employee_email IS NOT NULL AND role IN ('ADMIN','SUPERVISOR')", emailIndex.GetFilter());

        var auditLogsEntity = designTimeModel.FindEntityType(typeof(AuditLogEntity))!;
        var auditEmployeeIndex = auditLogsEntity.GetIndexes()
            .Single(i => i.GetDatabaseName() == "ix_audit_logs_employee");
        Assert.Equal(
            ["employee_id", "created_at"],
            auditEmployeeIndex.Properties.Select(p => p.GetColumnName()).ToArray());
    }

    [Fact]
    public void AuthRepository_HashPassword_ProducesPbkdf2FormatAndVerifies()
    {
        string hash = AuthRepository.HashPassword("Secret123!");
        Assert.StartsWith("pbkdf2$100000$", hash, StringComparison.Ordinal);
        Assert.Equal(4, hash.Split('$').Length);

        Assert.True(AuthRepository.VerifyPassword("Secret123!", hash));
        Assert.False(AuthRepository.VerifyPassword("WrongPassword!", hash));
        Assert.False(AuthRepository.VerifyPassword("", hash));
    }

    [Theory]
    [InlineData("ACTIVE", "ADMIN", "admin", "hash", true)]
    [InlineData("ACTIVE", "SUPERVISOR", "sup1", "hash", true)]
    [InlineData("ACTIVE", "EMPLOYEE", "emp1", "hash", false)]
    [InlineData("ACTIVE", "EMPLOYEE", null, null, false)]
    [InlineData("INACTIVE", "ADMIN", "admin", "hash", false)]
    [InlineData("RESIGNED", "SUPERVISOR", "sup1", "hash", false)]
    [InlineData("TERMINATED", "ADMIN", "admin", "hash", false)]
    [InlineData("ACTIVE", "ADMIN", null, "hash", false)]
    [InlineData("ACTIVE", "ADMIN", "   ", "hash", false)]
    [InlineData("ACTIVE", "SUPERVISOR", "sup1", null, false)]
    [InlineData("ACTIVE", "SUPERVISOR", "sup1", "   ", false)]
    public void AuthRepository_IsEligibleForLogin_EnforcesStatusRoleAndCredentials(
        string status,
        string role,
        string? username,
        string? passwordHash,
        bool expected)
    {
        var employee = new EmployeeEntity
        {
            EmployeeId = 1,
            CompanyId = 1,
            EmployeeCode = "EMP-001",
            EmployeeName = "Test User",
            Status = status,
            Role = role,
            Username = username,
            PasswordHash = passwordHash
        };

        Assert.Equal(expected, AuthRepository.IsEligibleForLogin(employee));
    }

    [Fact]
    public void AuthenticatedUser_IsAdmin_ComputedFromRole()
    {
        var admin = new AuthenticatedUser(1, "admin", "Admin User", "admin@mct.local", "ADMIN", 1, [1, 2]);
        var supervisor = new AuthenticatedUser(2, "sup", "Supervisor User", null, "SUPERVISOR", 1, [1]);

        Assert.True(admin.IsAdmin);
        Assert.False(supervisor.IsAdmin);
        Assert.Null(supervisor.Email);
        Assert.Equal([1L, 2L], admin.AssignedCompanyIds);
    }

    [Fact]
    public void DbContextFactory_ResolveConnectionString_AppliesEnvironmentVariables()
    {
        string? prevPass = Environment.GetEnvironmentVariable("DB_PASSWORD");
        try
        {
            Environment.SetEnvironmentVariable("DB_PASSWORD", "test_secret_123");
            string conn = DbContextFactory.ResolveConnectionString("Host=localhost;Port=5432;Database=mct_payroll;Username=postgres");
            Assert.Contains("Password=test_secret_123", conn, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("DB_PASSWORD", prevPass);
        }
    }
}
