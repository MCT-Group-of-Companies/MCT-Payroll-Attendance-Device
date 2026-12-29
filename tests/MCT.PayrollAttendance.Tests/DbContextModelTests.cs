using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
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
    public void PayrollDbContext_BuildsEntitySchemaWithSupabaseAuthLinkAndNoPasswordHash()
    {
        using var db = CreateDesignTimeContext();
        var entityTypes = db.Model.GetEntityTypes().ToList();
        var tableNames = entityTypes.Select(e => e.GetTableName()).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(28, entityTypes.Count);

        // Dropped tables must not exist
        Assert.DoesNotContain("users", tableNames);
        Assert.DoesNotContain("user_companies", tableNames);
        Assert.DoesNotContain("roles", tableNames);
        Assert.DoesNotContain("permissions", tableNames);
        Assert.DoesNotContain("role_permissions", tableNames);
        Assert.DoesNotContain("password_reset_tokens", tableNames);

        // Core and auth tables must exist
        Assert.Contains("companies", tableNames);
        Assert.Contains("employees", tableNames);
        Assert.Contains("employee_benefits", tableNames);
        Assert.Contains("employee_deduction_settings", tableNames);
        Assert.Contains("employee_companies", tableNames);
        Assert.Contains("auth_sessions", tableNames);
        Assert.Contains("attendance", tableNames);
        Assert.Contains("attendance_adjustment_details", tableNames);
        Assert.Contains("payrolls", tableNames);
        Assert.Contains("shifts", tableNames);
        Assert.Contains("audit_logs", tableNames);

        // Employees dropped password_hash and added auth_user_id
        var employeesEntity = entityTypes.Single(e => e.GetTableName() == "employees");
        var employeeColumns = employeesEntity.GetProperties().Select(p => p.GetColumnName()).ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain("username", employeeColumns);
        Assert.DoesNotContain("password_hash", employeeColumns);
        Assert.DoesNotContain("department", employeeColumns);
        Assert.DoesNotContain("company_id", employeeColumns);
        Assert.Contains("employee_email", employeeColumns);
        Assert.Contains("role", employeeColumns);
        Assert.Contains("auth_user_id", employeeColumns);
        Assert.Contains("failed_login_attempts", employeeColumns);
        Assert.Contains("locked_until", employeeColumns);
        Assert.Contains("last_login_at", employeeColumns);
        Assert.Contains("date_hired", employeeColumns);
        Assert.Contains("shift", employeeColumns);
        Assert.Contains("working_days", employeeColumns);

        var benefitsEntity = entityTypes.Single(e => e.GetTableName() == "employee_benefits");
        var benefitColumns = benefitsEntity.GetProperties().Select(p => p.GetColumnName()).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("has_withholding_tax", benefitColumns);
        Assert.Contains("withholding_tax_amount", benefitColumns);

        // auth_sessions columns
        var sessionsEntity = entityTypes.Single(e => e.GetTableName() == "auth_sessions");
        var sessionColumns = sessionsEntity.GetProperties().Select(p => p.GetColumnName()).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("session_id", sessionColumns);
        Assert.Contains("employee_id", sessionColumns);
        Assert.Contains("token_hash", sessionColumns);
        Assert.Contains("machine_name", sessionColumns);
        Assert.Contains("created_at", sessionColumns);
        Assert.Contains("last_activity_at", sessionColumns);
        Assert.Contains("expires_at", sessionColumns);
        Assert.Contains("revoked_at", sessionColumns);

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
    public void PayrollDbContext_AllEmployeeForeignKeysTargetEmployeesWithExpectedDeleteBehaviorsAndNoShadowFks()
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

        // Verify all foreign keys pointing to employees(employee_id)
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
            ("attendance", "employee_id", "employee_id", DeleteBehavior.Cascade),
            ("attendance", "recorded_by", "employee_id", DeleteBehavior.SetNull),
            ("attendance_adjustment_details", "voided_by", "employee_id", DeleteBehavior.SetNull),
            ("attendance_files", "committed_by", "employee_id", DeleteBehavior.SetNull),
            ("attendance_files", "uploaded_by", "employee_id", DeleteBehavior.SetNull),
            ("attendance_imports", "matched_employee_id", "employee_id", DeleteBehavior.SetNull),
            ("attendance_imports", "updated_by", "employee_id", DeleteBehavior.SetNull),
            ("audit_logs", "employee_id", "employee_id", DeleteBehavior.SetNull),
            ("auth_sessions", "employee_id", "employee_id", DeleteBehavior.Cascade),
            ("employee_allowances", "employee_id", "employee_id", DeleteBehavior.Cascade),
            ("employee_benefits", "employee_id", "employee_id", DeleteBehavior.Cascade),
            ("employee_companies", "employee_id", "employee_id", DeleteBehavior.Cascade),
            ("employee_deduction_settings", "employee_id", "employee_id", DeleteBehavior.Cascade),
            ("employee_deduction_settings", "updated_by", "employee_id", DeleteBehavior.SetNull),
            ("employee_deductions", "created_by", "employee_id", DeleteBehavior.SetNull),
            ("employee_deductions", "employee_id", "employee_id", DeleteBehavior.Cascade),
            ("employee_deductions", "returned_by", "employee_id", DeleteBehavior.SetNull),
            ("employee_salaries", "employee_id", "employee_id", DeleteBehavior.Cascade),
            ("payroll_adjustments", "created_by", "employee_id", DeleteBehavior.SetNull),
            ("payroll_adjustments", "employee_id", "employee_id", DeleteBehavior.Cascade),
            ("payroll_details", "employee_id", "employee_id", DeleteBehavior.Cascade),
            ("payroll_item_rule_employees", "employee_id", "employee_id", DeleteBehavior.Cascade),
            ("payrolls", "approved_by", "employee_id", DeleteBehavior.SetNull),
            ("payrolls", "created_by", "employee_id", DeleteBehavior.SetNull),
            ("payrolls", "distributed_by", "employee_id", DeleteBehavior.SetNull),
        };

        Assert.Equal(expectedEmployeeFks, employeeFks);

        // Verify audit_logs.company_id is ON DELETE SET NULL and employees.company_id is removed.
        var companyFks = entityTypes
            .SelectMany(e => e.GetForeignKeys())
            .Where(fk => fk.PrincipalEntityType.GetTableName() == "companies")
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
                ("attendance", "company_id", DeleteBehavior.Cascade),
                ("attendance_files", "company_id", DeleteBehavior.Cascade),
                ("audit_logs", "company_id", DeleteBehavior.SetNull),
                ("contribution_rates", "company_id", DeleteBehavior.Cascade),
                ("employee_companies", "company_id", DeleteBehavior.Cascade),
                ("employee_deduction_settings", "company_id", DeleteBehavior.Cascade),
                ("employee_deductions", "company_id", DeleteBehavior.Cascade),
                ("holidays", "company_id", DeleteBehavior.Cascade),
                ("payroll_item_rules", "company_id", DeleteBehavior.Cascade),
                ("payroll_item_types", "company_id", DeleteBehavior.Cascade),
                ("payroll_periods", "company_id", DeleteBehavior.SetNull),
                ("payroll_settings", "company_id", DeleteBehavior.Cascade),
                ("payrolls", "company_id", DeleteBehavior.Cascade),
                ("shifts", "company_id", DeleteBehavior.Cascade),
                ("tax_brackets", "company_id", DeleteBehavior.Cascade),
            },
            companyFks);

        Assert.Null(entityTypes.Single(e => e.GetTableName() == "employees").FindProperty("CompanyId"));
    }

    [Fact]
    public void PayrollDbContext_DeclaresUpdatedConstraintsAndAuthIndexes()
    {
        using var db = CreateDesignTimeContext();
        var designTimeModel = db.GetService<IDesignTimeModel>().Model;
        var employeesEntity = designTimeModel.FindEntityType(typeof(EmployeeEntity))!;

        var checkConstraints = employeesEntity.GetCheckConstraints().ToList();
        var roleCheck = Assert.Single(checkConstraints, c => c.Name == "ck_employees_role_credentials");
        Assert.DoesNotContain("username", roleCheck.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("employee_email", roleCheck.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(checkConstraints, c => c.Name == "ck_employees_failed_login_attempts");

        Assert.DoesNotContain(employeesEntity.GetIndexes(), i => i.GetDatabaseName() == "ux_employees_username");

        // ux_employees_email is replaced by raw SQL functional unique index ux_employees_email_all in migration
        Assert.DoesNotContain(employeesEntity.GetIndexes(), i => i.GetDatabaseName() == "ux_employees_email");
        // IX_employees_employee_code is replaced by raw SQL functional unique index ux_employees_code_lower in migration
        Assert.DoesNotContain(employeesEntity.GetIndexes(), i => i.GetDatabaseName() == "IX_employees_employee_code");

        var sessionsEntity = designTimeModel.FindEntityType(typeof(AuthSessionEntity))!;
        var sessionTokenIndex = sessionsEntity.GetIndexes()
            .Single(i => i.GetDatabaseName() == "ux_auth_sessions_token_hash");
        Assert.True(sessionTokenIndex.IsUnique);
        Assert.Contains(sessionsEntity.GetIndexes(), i => i.GetDatabaseName() == "ix_auth_sessions_employee_active");

        var employeeEntity = designTimeModel.FindEntityType(typeof(EmployeeEntity))!;
        var authUserIndex = employeeEntity.GetIndexes()
            .Single(i => i.GetDatabaseName() == "ux_employees_auth_user_id");
        Assert.True(authUserIndex.IsUnique);

        var auditLogsEntity = designTimeModel.FindEntityType(typeof(AuditLogEntity))!;
        var auditEmployeeIndex = auditLogsEntity.GetIndexes()
            .Single(i => i.GetDatabaseName() == "ix_audit_logs_employee");
        Assert.Equal(
            ["employee_id", "created_at"],
            auditEmployeeIndex.Properties.Select(p => p.GetColumnName()).ToArray());
    }

    [Theory]
    [InlineData("ACTIVE", "ADMIN", "admin@mct.local", false, true)]
    [InlineData("ACTIVE", "SUPERVISOR", "sup1@mct.local", true, true)]
    [InlineData("ACTIVE", "SUPERVISOR", "sup2@mct.local", false, false)]
    [InlineData("ACTIVE", "EMPLOYEE", "emp1@mct.local", true, false)]
    [InlineData("ACTIVE", "EMPLOYEE", null, false, false)]
    [InlineData("INACTIVE", "ADMIN", "admin@mct.local", true, false)]
    [InlineData("RESIGNED", "SUPERVISOR", "sup1@mct.local", true, false)]
    [InlineData("TERMINATED", "ADMIN", "admin@mct.local", true, false)]
    [InlineData("ACTIVE", "ADMIN", null, true, false)]
    [InlineData("ACTIVE", "ADMIN", "   ", true, false)]
    public void AuthRepository_IsEligibleForLogin_EnforcesStatusRoleAndEmail(
        string status,
        string role,
        string? email,
        bool hasActiveCompany,
        bool expected)
    {
        var employee = new EmployeeEntity
        {
            EmployeeId = 1,
            EmployeeCode = "EMP-001",
            EmployeeName = "Test User",
            EmployeeEmail = email,
            Status = status,
            Role = role,
            EmployeeCompanies = hasActiveCompany
                ? [new EmployeeCompanyEntity { EmployeeId = 1, CompanyId = 1, Company = new CompanyEntity { CompanyId = 1, CompanyName = "MCT", IsActive = true } }]
                : []
        };

        Assert.Equal(expected, AuthRepository.IsEligibleForLogin(employee));
    }

    [Fact]
    public void AuthenticatedUser_IsAdmin_ComputedFromRole()
    {
        var admin = new AuthenticatedUser(1, "Admin User", "admin@mct.local", "ADMIN", [1, 2]);
        var supervisor = new AuthenticatedUser(2, "Supervisor User", "sup@mct.local", "SUPERVISOR", [1]);

        Assert.True(admin.IsAdmin);
        Assert.False(supervisor.IsAdmin);
        Assert.Equal("sup@mct.local", supervisor.Email);
        Assert.Equal([1L, 2L], admin.AssignedCompanyIds);
    }

    [Fact]
    public void DbContextFactory_ResolveConnectionString_DefaultsSslModePreferAndHonorsOverride()
    {
        string? prevPass = Environment.GetEnvironmentVariable("DB_PASSWORD");
        string? prevSsl = Environment.GetEnvironmentVariable("DB_SSL_MODE");
        string? prevFull = Environment.GetEnvironmentVariable("PAYROLL_DB_CONNECTION");
        try
        {
            Environment.SetEnvironmentVariable("PAYROLL_DB_CONNECTION", null);
            Environment.SetEnvironmentVariable("DB_SSL_MODE", null);
            Environment.SetEnvironmentVariable("DB_PASSWORD", "test_secret_123");

            // Defaults to SslMode=Prefer when omitted
            string defaultConn = DbContextFactory.ResolveConnectionString("Host=localhost;Port=5432;Database=mct_payroll;Username=postgres");
            var defaultBuilder = new Npgsql.NpgsqlConnectionStringBuilder(defaultConn);
            Assert.Equal("test_secret_123", defaultBuilder.Password);
            Assert.Equal(Npgsql.SslMode.Prefer, defaultBuilder.SslMode);

            // Preserves explicit SslMode in base connection string when DB_SSL_MODE is not set
            string explicitConn = DbContextFactory.ResolveConnectionString("Host=localhost;Port=5432;Database=mct_payroll;Username=postgres;SslMode=Disable");
            Assert.Equal(Npgsql.SslMode.Disable, new Npgsql.NpgsqlConnectionStringBuilder(explicitConn).SslMode);

            // DB_SSL_MODE overrides base connection string
            Environment.SetEnvironmentVariable("DB_SSL_MODE", "Require");
            string overrideConn = DbContextFactory.ResolveConnectionString("Host=localhost;Port=5432;Database=mct_payroll;Username=postgres;SslMode=Disable");
            Assert.Equal(Npgsql.SslMode.Require, new Npgsql.NpgsqlConnectionStringBuilder(overrideConn).SslMode);

            // Unrecognized DB_SSL_MODE fails closed
            Environment.SetEnvironmentVariable("DB_SSL_MODE", "NotAValidMode");
            Assert.Throws<InvalidOperationException>(() =>
                DbContextFactory.ResolveConnectionString("Host=localhost;Port=5432;Database=mct_payroll;Username=postgres"));

            // Numeric DB_SSL_MODE also fails closed
            Environment.SetEnvironmentVariable("DB_SSL_MODE", "999");
            Assert.Throws<InvalidOperationException>(() =>
                DbContextFactory.ResolveConnectionString("Host=localhost;Port=5432;Database=mct_payroll;Username=postgres"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("DB_PASSWORD", prevPass);
            Environment.SetEnvironmentVariable("DB_SSL_MODE", prevSsl);
            Environment.SetEnvironmentVariable("PAYROLL_DB_CONNECTION", prevFull);
            DbContextFactory.ResetCache();
        }
    }

    [Fact]
    public void DbContextFactory_ResolveReachableHost_SkipsLocalhostIpLiteralsAndVerifyFull()
    {
        const string localhostConn = "Host=localhost;Port=5432;Database=mct_payroll;Username=postgres";
        Assert.Equal(localhostConn, DbContextFactory.ResolveReachableHost(localhostConn));

        const string ipConn = "Host=127.0.0.1;Port=5432;Database=mct_payroll;Username=postgres";
        Assert.Equal(ipConn, DbContextFactory.ResolveReachableHost(ipConn));

        const string verifyFullConn = "Host=db.example.com;Port=5432;Database=mct_payroll;Username=postgres;SSL Mode=VerifyFull";
        Assert.Equal(verifyFullConn, DbContextFactory.ResolveReachableHost(verifyFullConn));
    }

    [Fact]
    public void PayrollDbContext_HasEfCoreMigrationsWithNoPendingModelChanges()
    {
        using var db = CreateDesignTimeContext();
        var migrations = db.Database.GetMigrations().ToList();

        Assert.NotEmpty(migrations);
        Assert.Contains(migrations, m => m.EndsWith("_InitialCreate", StringComparison.Ordinal));
        Assert.False(db.Database.HasPendingModelChanges());
    }

    /// <summary>A migration made after a branch merge can repeat earlier ones, and then a new database cannot be built.</summary>
    [Fact]
    public void Migrations_NeverCreateWhatExists_OrDropWhatIsGone()
    {
        using var db = CreateDesignTimeContext();
        var assembly = db.GetService<IMigrationsAssembly>();
        var existing = new HashSet<string>();
        var problems = new List<string>();
        foreach (var (id, type) in assembly.Migrations.OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            void Create(string item)
            {
                if (!existing.Add(item))
                {
                    problems.Add($"{id} creates {item} again");
                }
            }
            void Drop(string item)
            {
                if (!existing.Remove(item))
                {
                    problems.Add($"{id} drops {item}, which is not there");
                }
            }

            foreach (MigrationOperation operation in assembly.CreateMigration(type, db.Database.ProviderName!).UpOperations)
            {
                switch (operation)
                {
                    case CreateTableOperation table:
                        Create($"table {table.Name}");
                        table.Columns.ForEach(c => Create($"column {table.Name}.{c.Name}"));
                        break;
                    case DropTableOperation table:
                        Drop($"table {table.Name}");
                        existing.RemoveWhere(i => i.StartsWith($"column {table.Name}.", StringComparison.Ordinal));
                        break;
                    case AddColumnOperation column:
                        Create($"column {column.Table}.{column.Name}");
                        break;
                    case DropColumnOperation column:
                        Drop($"column {column.Table}.{column.Name}");
                        break;
                    case CreateIndexOperation index:
                        Create($"index {index.Name}");
                        break;
                    case DropIndexOperation index:
                        Drop($"index {index.Name}");
                        break;
                }
            }
        }

        Assert.NotEmpty(existing);
        Assert.Empty(problems);
    }
}
