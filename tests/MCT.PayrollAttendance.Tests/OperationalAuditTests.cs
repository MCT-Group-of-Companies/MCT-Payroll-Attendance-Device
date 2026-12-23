using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Operations;

namespace MCT.PayrollAttendance.Tests;

public sealed class OperationalAuditTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<PayrollDbContext> _dbOptions;
    private readonly TestClock _clock;
    private readonly FakeSupabaseAuthClient _supabaseAuth;
    private readonly AuthenticationService _authService;
    private readonly AuthorizationService _authzService;
    private readonly OperationalAuditService _opsAudit;

    public OperationalAuditTests()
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

        _clock = new TestClock(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        var authRepo = new AuthRepository(CreateContext);
        var sessionRepo = new SessionRepository(CreateContext);
        var auditRepo = new AuditLogRepository(CreateContext);
        _supabaseAuth = new FakeSupabaseAuthClient();
        _authService = new AuthenticationService(authRepo, sessionRepo, auditRepo, _clock, new AuthSecurityOptions(), _supabaseAuth);
        _authzService = new AuthorizationService(CreateContext, auditRepo, _clock);
        _opsAudit = new OperationalAuditService(_authzService, auditRepo, _clock);
    }

    private PayrollDbContext CreateContext() => DbContextFactory.Create(_dbOptions);

    public void Dispose() => _connection.Dispose();

    private async Task<(long CompanyId, long UserId, string Token)> SeedSupervisorAsync()
    {
        DateTimeOffset now = _clock.GetUtcNow();
        Guid authId = _supabaseAuth.Register("ops-sup@mct.local", "Pass1234!");

        long companyId;
        long userId;
        await using (var db = CreateContext())
        {
            var company = new CompanyEntity
            {
                CompanyName = "Ops Co",
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.Companies.Add(company);
            await db.SaveChangesAsync();
            companyId = company.CompanyId;

            var user = new EmployeeEntity
            {
                EmployeeCode = "SUP-OPS-01",
                EmployeeName = "Ops Supervisor",
                EmployeeEmail = "ops-sup@mct.local",
                AuthUserId = authId,
                Role = AuthRepository.RoleSupervisor,
                Status = "ACTIVE",
                CompanyId = companyId,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.Employees.Add(user);
            await db.SaveChangesAsync();
            userId = user.EmployeeId;

            db.EmployeeCompanies.Add(new EmployeeCompanyEntity
            {
                EmployeeId = userId,
                CompanyId = companyId,
                CreatedAt = now
            });
            await db.SaveChangesAsync();
        }

        var login = await _authService.LoginAsync(new LoginRequest("ops-sup@mct.local", "Pass1234!"));
        Assert.True(login.Succeeded, login.Message);
        return (companyId, userId, login.SessionToken!);
    }

    [Fact]
    public async Task OperationalAuditService_RecordsAttendanceDeductionAndPayrollConfigChanges()
    {
        var (companyId, userId, token) = await SeedSupervisorAsync();

        var attRes = await _opsAudit.RecordAttendanceUpdatedAsync(
            token,
            companyId,
            "EMP-001",
            "Jane Doe",
            new DateTime(2026, 12, 23),
            new { status = "Late" },
            new { status = "Early" });
        Assert.True(attRes.IsSuccess);

        var dedRes = await _opsAudit.RecordDeductionAddedAsync(
            token,
            companyId,
            "DED-001",
            "EMP-001",
            "Jane Doe",
            "EmployeeLoan",
            "Calamity Loan",
            500m,
            5000m);
        Assert.True(dedRes.IsSuccess);

        var cfgRes = await _opsAudit.RecordPayrollConfigChangedAsync(
            token,
            companyId,
            "UPDATE",
            "payroll_config",
            new { working_days = 22 },
            new { working_days = 26 });
        Assert.True(cfgRes.IsSuccess);

        await using var db = CreateContext();
        var attAudit = await db.AuditLogs.SingleAsync(a => a.Module == "ATTENDANCE" && a.Action == "UPDATE");
        Assert.Equal(userId, attAudit.EmployeeId);
        Assert.Equal(companyId, attAudit.CompanyId);
        Assert.Equal("attendance_logs", attAudit.TableName);

        var dedAudit = await db.AuditLogs.SingleAsync(a => a.Module == "DEDUCTION" && a.Action == "CREATE");
        Assert.Equal(userId, dedAudit.EmployeeId);
        Assert.Equal(companyId, dedAudit.CompanyId);
        Assert.Equal("employee_deductions", dedAudit.TableName);

        var cfgAudit = await db.AuditLogs.SingleAsync(a => a.Module == "PAYROLL_CONFIG" && a.Action == "UPDATE");
        Assert.Equal(userId, cfgAudit.EmployeeId);
        Assert.Equal(companyId, cfgAudit.CompanyId);
        Assert.Equal("payroll_config", cfgAudit.TableName);
    }

    private sealed class TestClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
