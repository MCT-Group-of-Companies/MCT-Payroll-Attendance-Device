using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Forms.Validation;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Admin;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Tests;

public sealed class CompanyManagementTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<PayrollDbContext> _dbOptions;
    private readonly TestClock _clock;
    private readonly AuthRepository _authRepo;
    private readonly SessionRepository _sessionRepo;
    private readonly AuditLogRepository _auditRepo;
    private readonly FakeSupabaseAuthClient _supabaseAuth;
    private readonly AuthenticationService _authService;
    private readonly AuthorizationService _authzService;
    private readonly CompanyRepository _companyRepo;
    private readonly CompanyService _companyService;

    public CompanyManagementTests()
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

        _clock = new TestClock(new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero));
        _authRepo = new AuthRepository(CreateContext);
        _sessionRepo = new SessionRepository(CreateContext);
        _auditRepo = new AuditLogRepository(CreateContext);
        _supabaseAuth = new FakeSupabaseAuthClient();
        _authService = new AuthenticationService(_authRepo, _sessionRepo, _auditRepo, _clock, new AuthSecurityOptions(), _supabaseAuth);
        _authzService = new AuthorizationService(CreateContext, _auditRepo, _clock);
        _companyRepo = new CompanyRepository(CreateContext);
        _companyService = new CompanyService(_authzService, CreateContext, _clock, _companyRepo);
    }

    private PayrollDbContext CreateContext() => DbContextFactory.Create(_dbOptions);

    public void Dispose() => _connection.Dispose();

    private async Task<(EmployeeEntity User, string Token)> SeedUserAndLoginAsync(
        string role,
        string email,
        params long[] companyIds)
    {
        DateTimeOffset now = _clock.GetUtcNow();
        Guid authId = _supabaseAuth.Register(email, "Pass1234!");

        long? primaryCompanyId = companyIds.Length > 0 ? companyIds[0] : null;
        await using (var db = CreateContext())
        {
            var user = new EmployeeEntity
            {
                EmployeeCode = $"{role[..3]}-{Guid.NewGuid():N}"[..16],
                EmployeeName = $"{role} User",
                EmployeeEmail = email,
                AuthUserId = authId,
                Role = role,
                Status = "ACTIVE",
                CompanyId = primaryCompanyId,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.Employees.Add(user);
            await db.SaveChangesAsync();

            foreach (long cid in companyIds)
            {
                db.EmployeeCompanies.Add(new EmployeeCompanyEntity
                {
                    EmployeeId = user.EmployeeId,
                    CompanyId = cid,
                    CreatedAt = now
                });
            }
            await db.SaveChangesAsync();
        }

        var login = await _authService.LoginAsync(new LoginRequest(email, "Pass1234!"));
        Assert.True(login.Succeeded, login.Message);

        await using (var db = CreateContext())
        {
            var entity = await db.Employees.SingleAsync(e => e.EmployeeEmail == email);
            return (entity, login.SessionToken!);
        }
    }

    private async Task<CompanyEntity> SeedCompanyAsync(string name, bool isActive = true)
    {
        DateTimeOffset now = _clock.GetUtcNow();
        await using var db = CreateContext();
        var company = new CompanyEntity
        {
            CompanyName = name,
            IsActive = isActive,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        return company;
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("Acme\nCorp", false)]
    [InlineData("Acme\tCorp", false)]
    [InlineData("Acme\0Corp", false)]
    [InlineData("123456789012345678901234567890123456789012345678901", false)]
    [InlineData("  Acme Corp  ", true)]
    [InlineData("12345678901234567890123456789012345678901234567890", true)]
    public void Validators_EnforceControlCharsRequiredAndMaxLength(string? input, bool expectedValid)
    {
        var formResult = CompanyFormValidator.Validate(input);
        bool backendValid = CompanyValidator.TryValidateCompanyName(input, out string normalized, out string? backendError);

        Assert.Equal(expectedValid, formResult.IsValid);
        Assert.Equal(expectedValid, backendValid);

        if (expectedValid)
        {
            Assert.Null(formResult.CompanyNameError);
            Assert.Null(backendError);
            Assert.Equal(input!.Trim(), formResult.NormalizedCompanyName);
            Assert.Equal(input.Trim(), normalized);
        }
        else
        {
            Assert.NotNull(formResult.CompanyNameError);
            Assert.NotNull(backendError);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validators_RejectNonPositiveCompanyId(long companyId)
    {
        Assert.NotNull(CompanyFormValidator.ValidateCompanyId(companyId));
        Assert.False(CompanyValidator.TryValidateCompanyId(companyId, out string? error));
        Assert.NotNull(error);
    }

    [Fact]
    public async Task CompanyService_DeniesNonAdminAndInvalidSession_AndLogsAccessDenied()
    {
        var company = await SeedCompanyAsync("MCT Alpha");
        var (supervisor, supToken) = await SeedUserAndLoginAsync(AuthRepository.RoleSupervisor, "sup@mct.local", company.CompanyId);

        var listRes = await _companyService.ListAsync(supToken);
        var createRes = await _companyService.CreateAsync(supToken, "New Co");
        var updateRes = await _companyService.UpdateAsync(supToken, company.CompanyId, "Renamed");
        var activeRes = await _companyService.SetActiveAsync(supToken, company.CompanyId, false);
        var deleteRes = await _companyService.DeleteAsync(supToken, company.CompanyId);

        Assert.Equal(ServiceErrorCode.Forbidden, listRes.ErrorCode);
        Assert.Equal(ServiceErrorCode.Forbidden, createRes.ErrorCode);
        Assert.Equal(ServiceErrorCode.Forbidden, updateRes.ErrorCode);
        Assert.Equal(ServiceErrorCode.Forbidden, activeRes.ErrorCode);
        Assert.Equal(ServiceErrorCode.Forbidden, deleteRes.ErrorCode);

        var badSessionRes = await _companyService.ListAsync("invalid-session-token");
        Assert.Equal(ServiceErrorCode.SessionInvalidated, badSessionRes.ErrorCode);

        await using var db = CreateContext();
        int deniedLogs = await db.AuditLogs
            .CountAsync(a => a.EmployeeId == supervisor.EmployeeId && a.Action == "ACCESS_DENIED");
        Assert.Equal(5, deniedLogs);
    }

    [Fact]
    public async Task UpdateAsync_HandlesNoOpCaseChangeInactiveRenameAndDuplicateConflict()
    {
        var (_, adminToken) = await SeedUserAndLoginAsync(AuthRepository.RoleAdmin, "admin@mct.local");
        var alpha = await SeedCompanyAsync("Alpha Corp", isActive: false);
        var beta = await SeedCompanyAsync("Beta Corp", isActive: true);

        DateTimeOffset initialUpdatedAt = alpha.UpdatedAt;

        // 1. Exact same trimmed name -> clean no-op (no UpdatedAt change, no UPDATE audit row)
        _clock.Advance(TimeSpan.FromMinutes(5));
        var noOpRes = await _companyService.UpdateAsync(adminToken, alpha.CompanyId, "  Alpha Corp  ");
        Assert.True(noOpRes.IsSuccess);
        Assert.Equal(initialUpdatedAt, noOpRes.Data!.UpdatedAt);

        await using (var db = CreateContext())
        {
            Assert.False(await db.AuditLogs.AnyAsync(a => a.Module == CompanyService.AuditModuleCompany && a.Action == "UPDATE"));
        }

        // 2. Duplicate name (case-insensitive) against Beta Corp -> Conflict
        var conflictRes = await _companyService.UpdateAsync(adminToken, alpha.CompanyId, "beta corp");
        Assert.Equal(ServiceErrorCode.Conflict, conflictRes.ErrorCode);

        // 3. Case-only rename on inactive company -> succeeds and writes UPDATE audit log
        _clock.Advance(TimeSpan.FromMinutes(5));
        var renameRes = await _companyService.UpdateAsync(adminToken, alpha.CompanyId, "ALPHA CORP");
        Assert.True(renameRes.IsSuccess);
        Assert.Equal("ALPHA CORP", renameRes.Data!.CompanyName);
        Assert.False(renameRes.Data.IsActive);
        Assert.True(renameRes.Data.UpdatedAt > initialUpdatedAt);

        await using (var db = CreateContext())
        {
            var audit = await db.AuditLogs.SingleAsync(a => a.Module == CompanyService.AuditModuleCompany && a.Action == "UPDATE");
            Assert.Equal("companies", audit.TableName);
            Assert.Equal(alpha.CompanyId, audit.RecordId);
            Assert.Contains("Alpha Corp", audit.OldValues);
            Assert.Contains("ALPHA CORP", audit.NewValues);
        }

        // 4. Missing company -> NotFound; invalid ID -> ValidationError
        var notFoundRes = await _companyService.UpdateAsync(adminToken, 99999, "Ghost Corp");
        Assert.Equal(ServiceErrorCode.NotFound, notFoundRes.ErrorCode);

        var invalidIdRes = await _companyService.UpdateAsync(adminToken, 0, "Ghost Corp");
        Assert.Equal(ServiceErrorCode.ValidationError, invalidIdRes.ErrorCode);
    }

    [Fact]
    public async Task SetActiveAsync_IsIdempotent_FixesNullCompanyIdBug_AndUpdatesStaffAndSessions()
    {
        var (_, adminToken) = await SeedUserAndLoginAsync(AuthRepository.RoleAdmin, "admin@mct.local");
        var companyA = await SeedCompanyAsync("Company A", isActive: true);
        var companyB = await SeedCompanyAsync("Company B", isActive: true);

        var (singleSup, singleSupToken) = await SeedUserAndLoginAsync(
            AuthRepository.RoleSupervisor, "single@mct.local", companyA.CompanyId);
        var (multiSup, multiSupToken) = await SeedUserAndLoginAsync(
            AuthRepository.RoleSupervisor, "multi@mct.local", companyA.CompanyId, companyB.CompanyId);

        DateTimeOffset now = _clock.GetUtcNow();
        long empInAId;
        long empNullCompanyId;
        long empResignedInAId;
        await using (var db = CreateContext())
        {
            var empInA = new EmployeeEntity
            {
                EmployeeCode = "EMP-A1",
                EmployeeName = "Active In A",
                Role = AuthRepository.RoleEmployee,
                Status = "ACTIVE",
                CompanyId = companyA.CompanyId,
                CreatedAt = now,
                UpdatedAt = now
            };
            var empNull = new EmployeeEntity
            {
                EmployeeCode = "EMP-NULL",
                EmployeeName = "Unassigned Active",
                Role = AuthRepository.RoleEmployee,
                Status = "ACTIVE",
                CompanyId = null,
                CreatedAt = now,
                UpdatedAt = now
            };
            var empResigned = new EmployeeEntity
            {
                EmployeeCode = "EMP-RES",
                EmployeeName = "Resigned In A",
                Role = AuthRepository.RoleEmployee,
                Status = "RESIGNED",
                CompanyId = companyA.CompanyId,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.Employees.AddRange(empInA, empNull, empResigned);
            await db.SaveChangesAsync();
            empInAId = empInA.EmployeeId;
            empNullCompanyId = empNull.EmployeeId;
            empResignedInAId = empResigned.EmployeeId;
        }

        // Idempotent no-op when already active
        _clock.Advance(TimeSpan.FromMinutes(1));
        var noOpRes = await _companyService.SetActiveAsync(adminToken, companyA.CompanyId, isActive: true);
        Assert.True(noOpRes.IsSuccess);
        Assert.Equal(now, noOpRes.Data!.UpdatedAt);

        // Deactivate Company A
        _clock.Advance(TimeSpan.FromMinutes(2));
        var deactivateRes = await _companyService.SetActiveAsync(adminToken, companyA.CompanyId, isActive: false);
        Assert.True(deactivateRes.IsSuccess);
        Assert.False(deactivateRes.Data!.IsActive);

        await using (var db = CreateContext())
        {
            var empInA = await db.Employees.FindAsync(empInAId);
            var empNull = await db.Employees.FindAsync(empNullCompanyId);
            var empResigned = await db.Employees.FindAsync(empResignedInAId);
            var singleSupEntity = await db.Employees.FindAsync(singleSup.EmployeeId);
            var multiSupEntity = await db.Employees.FindAsync(multiSup.EmployeeId);

            Assert.Equal("INACTIVE", empInA!.Status);
            Assert.Equal("ACTIVE", empNull!.Status); // Bug fix: CompanyId == null must not be inactivated
            Assert.Equal("RESIGNED", empResigned!.Status);
            Assert.Equal("INACTIVE", singleSupEntity!.Status);
            Assert.Equal("ACTIVE", multiSupEntity!.Status);
            Assert.Equal(companyB.CompanyId, multiSupEntity.CompanyId);

            Assert.All(
                await db.AuthSessions.Where(s => s.EmployeeId == singleSup.EmployeeId).ToListAsync(),
                s => Assert.NotNull(s.RevokedAt));
        }

        // Single-company supervisor session is invalidated; multi-company supervisor still allowed
        var singleAuth = await _authzService.AuthorizeAsync(singleSupToken, Permission.ViewDashboard);
        Assert.Equal(AuthorizationOutcome.SessionInvalidated, singleAuth.Outcome);

        var multiAuth = await _authzService.AuthorizeAsync(multiSupToken, Permission.ViewDashboard, targetCompanyId: companyB.CompanyId);
        Assert.Equal(AuthorizationOutcome.Allowed, multiAuth.Outcome);

        // Reactivating Company A leaves previously inactivated staff INACTIVE
        _clock.Advance(TimeSpan.FromMinutes(2));
        var reactivateRes = await _companyService.SetActiveAsync(adminToken, companyA.CompanyId, isActive: true);
        Assert.True(reactivateRes.IsSuccess);
        Assert.True(reactivateRes.Data!.IsActive);

        await using (var db = CreateContext())
        {
            var empInA = await db.Employees.FindAsync(empInAId);
            var singleSupEntity = await db.Employees.FindAsync(singleSup.EmployeeId);
            Assert.Equal("INACTIVE", empInA!.Status);
            Assert.Equal("INACTIVE", singleSupEntity!.Status);

            Assert.True(await db.AuditLogs.AnyAsync(a => a.Module == CompanyService.AuditModuleCompany && a.Action == "DEACTIVATE"));
            Assert.True(await db.AuditLogs.AnyAsync(a => a.Module == CompanyService.AuditModuleCompany && a.Action == "REACTIVATE"));

            // Cascaded employee and supervisor changes must also be recorded in AuditLogs
            Assert.True(await db.AuditLogs.AnyAsync(a => a.Module == "EMPLOYEE" && a.Action == "DEACTIVATE" && a.RecordId == empInAId));
            Assert.False(await db.AuditLogs.AnyAsync(a => a.Module == "EMPLOYEE" && a.Action == "DEACTIVATE" && a.RecordId == empNullCompanyId));
            Assert.False(await db.AuditLogs.AnyAsync(a => a.Module == "EMPLOYEE" && a.Action == "DEACTIVATE" && a.RecordId == empResignedInAId));
            Assert.True(await db.AuditLogs.AnyAsync(a => a.Module == "USER" && a.Action == "DEACTIVATE" && a.RecordId == singleSup.EmployeeId));
            Assert.True(await db.AuditLogs.AnyAsync(a => a.Module == "USER" && a.Action == "REASSIGN" && a.RecordId == multiSup.EmployeeId));
        }
    }

    [Fact]
    public async Task DeleteAsync_RemovesCompany_UpdatesStaffAndSessions_AndWritesAuditLog()
    {
        var (_, adminToken) = await SeedUserAndLoginAsync(AuthRepository.RoleAdmin, "admin@mct.local");
        var companyA = await SeedCompanyAsync("Delete Me", isActive: true);
        var companyB = await SeedCompanyAsync("Keep Me", isActive: true);

        var (singleSup, _) = await SeedUserAndLoginAsync(
            AuthRepository.RoleSupervisor, "sup-del@mct.local", companyA.CompanyId);
        var (multiSup, _) = await SeedUserAndLoginAsync(
            AuthRepository.RoleSupervisor, "sup-keep@mct.local", companyA.CompanyId, companyB.CompanyId);

        DateTimeOffset now = _clock.GetUtcNow();
        long empId;
        await using (var db = CreateContext())
        {
            var emp = new EmployeeEntity
            {
                EmployeeCode = "EMP-DEL1",
                EmployeeName = "Emp Delete",
                Role = AuthRepository.RoleEmployee,
                Status = "ACTIVE",
                CompanyId = companyA.CompanyId,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.Employees.Add(emp);
            await db.SaveChangesAsync();
            empId = emp.EmployeeId;
        }

        var res = await _companyService.DeleteAsync(adminToken, companyA.CompanyId);
        Assert.True(res.IsSuccess);
        Assert.Equal(1, res.Data!.InactivatedEmployeesCount);
        Assert.Equal(1, res.Data.InactivatedSupervisorsCount);

        await using (var db = CreateContext())
        {
            Assert.Null(await db.Companies.FindAsync(companyA.CompanyId));

            var emp = await db.Employees.FindAsync(empId);
            Assert.Equal("INACTIVE", emp!.Status);
            Assert.Null(emp.CompanyId);

            var singleSupEntity = await db.Employees.FindAsync(singleSup.EmployeeId);
            Assert.Equal("INACTIVE", singleSupEntity!.Status);
            Assert.Null(singleSupEntity.CompanyId);

            var multiSupEntity = await db.Employees.FindAsync(multiSup.EmployeeId);
            Assert.Equal("ACTIVE", multiSupEntity!.Status);
            Assert.Equal(companyB.CompanyId, multiSupEntity.CompanyId);

            var audit = await db.AuditLogs.SingleAsync(a => a.Module == CompanyService.AuditModuleCompany && a.Action == "DELETE");
            Assert.Null(audit.CompanyId);
            Assert.Equal(companyA.CompanyId, audit.RecordId);
            Assert.Contains("Delete Me", audit.OldValues);
            using var doc = JsonDocument.Parse(audit.NewValues!);
            Assert.Equal(1, doc.RootElement.GetProperty("inactivated_employees").GetInt32());
            Assert.Equal(1, doc.RootElement.GetProperty("inactivated_supervisors").GetInt32());

            // Cascaded employee and supervisor changes must also be recorded in AuditLogs
            var empAudit = await db.AuditLogs.SingleAsync(a => a.Module == "EMPLOYEE" && a.Action == "DEACTIVATE" && a.RecordId == empId);
            Assert.Null(empAudit.CompanyId);

            var singleSupAudit = await db.AuditLogs.SingleAsync(a => a.Module == "USER" && a.Action == "DEACTIVATE" && a.RecordId == singleSup.EmployeeId);
            Assert.Null(singleSupAudit.CompanyId);

            var multiSupAudit = await db.AuditLogs.SingleAsync(a => a.Module == "USER" && a.Action == "REASSIGN" && a.RecordId == multiSup.EmployeeId);
            Assert.Equal(companyB.CompanyId, multiSupAudit.CompanyId);
        }
    }

    private sealed class TestClock(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;
        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
        public override DateTimeOffset GetUtcNow() => _utcNow;
    }
}
