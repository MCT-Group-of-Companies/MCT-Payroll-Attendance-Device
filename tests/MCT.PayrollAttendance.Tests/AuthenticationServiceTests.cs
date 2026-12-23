using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Utils;

namespace MCT.PayrollAttendance.Tests;

public sealed class AuthenticationServiceTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<PayrollDbContext> _dbOptions;
    private readonly FakeTimeProvider _clock;
    private readonly AuthRepository _authRepo;
    private readonly SessionRepository _sessionRepo;
    private readonly AuditLogRepository _auditRepo;
    private readonly FakeSupabaseAuthClient _supabaseAuth;
    private readonly AuthenticationService _service;

    public AuthenticationServiceTests()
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

        _clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 22, 8, 0, 0, TimeSpan.Zero));
        _authRepo = new AuthRepository(CreateContext);
        _sessionRepo = new SessionRepository(CreateContext);
        _auditRepo = new AuditLogRepository(CreateContext);
        _supabaseAuth = new FakeSupabaseAuthClient();
        _service = new AuthenticationService(_authRepo, _sessionRepo, _auditRepo, _clock, new AuthSecurityOptions(), _supabaseAuth);
    }

    private PayrollDbContext CreateContext() => DbContextFactory.Create(_dbOptions);

    public void Dispose()
    {
        _connection.Dispose();
    }

    private async Task<EmployeeEntity> SeedEmployeeAsync(
        string email,
        string? password,
        string role = AuthRepository.RoleAdmin,
        string status = "ACTIVE",
        string code = "ADMIN-001",
        bool linkAuthUserId = true)
    {
        Guid? authUserId = null;
        if (!string.IsNullOrEmpty(password))
        {
            Guid registered = _supabaseAuth.Register(email, password, status == "ACTIVE");
            if (linkAuthUserId)
            {
                authUserId = registered;
            }
        }

        await using var db = CreateContext();
        var company = await db.Companies.FirstOrDefaultAsync();
        if (company is null)
        {
            company = new CompanyEntity
            {
                CompanyName = "MCT",
                IsActive = true,
                CreatedAt = _clock.GetUtcNow(),
                UpdatedAt = _clock.GetUtcNow()
            };
            db.Companies.Add(company);
            await db.SaveChangesAsync();
        }

        var emp = new EmployeeEntity
        {
            CompanyId = company.CompanyId,
            EmployeeCode = code,
            EmployeeName = "Payroll Admin",
            EmployeeEmail = email,
            Status = status,
            Role = role,
            AuthUserId = authUserId,
            FailedLoginAttempts = 0,
            LockedUntil = null,
            CreatedAt = _clock.GetUtcNow(),
            UpdatedAt = _clock.GetUtcNow()
        };
        db.Employees.Add(emp);
        await db.SaveChangesAsync();

        db.EmployeeCompanies.Add(new EmployeeCompanyEntity
        {
            EmployeeId = emp.EmployeeId,
            CompanyId = company.CompanyId,
            CreatedAt = _clock.GetUtcNow()
        });
        await db.SaveChangesAsync();

        return emp;
    }

    [Fact]
    public async Task LoginAsync_HappyPath_CreatesHashedSessionAndWritesAuditLog()
    {
        var admin = await SeedEmployeeAsync("admin@mct.local", "PayrollPass123!");

        AuthResult result = await _service.LoginAsync(new LoginRequest("  ADMIN@mct.local ", "PayrollPass123!"), "WORKSTATION-01");

        Assert.True(result.Succeeded);
        Assert.NotNull(result.User);
        Assert.NotNull(result.SessionToken);
        Assert.False(string.IsNullOrWhiteSpace(result.SupabaseAccessToken));
        Assert.Equal(admin.EmployeeId, result.User!.EmployeeId);
        Assert.Equal("admin@mct.local", result.User.Email);
        Assert.True(result.User.IsAdmin);
        Assert.Contains(admin.CompanyId!.Value, result.User.AssignedCompanyIds);

        await using var db = CreateContext();
        var session = await db.AuthSessions.SingleAsync();
        Assert.Equal(TokenGenerator.ComputeSha256Hex(result.SessionToken!), session.TokenHash);
        Assert.NotEqual(result.SessionToken, session.TokenHash);
        Assert.Equal("WORKSTATION-01", session.MachineName);
        Assert.Equal(_clock.GetUtcNow().AddHours(2), session.ExpiresAt);
        Assert.Null(session.RevokedAt);

        var audit = await db.AuditLogs.SingleAsync();
        Assert.Equal("AUTH", audit.Module);
        Assert.Equal("LOGIN_SUCCESS", audit.Action);
        Assert.Equal("employees", audit.TableName);
        Assert.Equal(admin.EmployeeId, audit.RecordId);
        Assert.Equal(admin.CompanyId, audit.CompanyId);
        Assert.DoesNotContain("PayrollPass123!", audit.NewValues ?? string.Empty);
        Assert.DoesNotContain(result.SessionToken!, audit.NewValues ?? string.Empty);
    }

    [Fact]
    public async Task LoginAsync_LockoutAfter5FailedAttempts_BlocksUntil15MinutesPass()
    {
        var admin = await SeedEmployeeAsync("admin@mct.local", "CorrectPass123!");

        for (int i = 1; i <= 4; i++)
        {
            AuthResult fail = await _service.LoginAsync(new LoginRequest("admin@mct.local", "WrongPass123!"));
            Assert.False(fail.Succeeded);
            Assert.Equal(AuthFailureReason.InvalidCredentials, fail.FailureReason);
            Assert.Equal(AuthenticationService.InvalidCredentialsMessage, fail.Message);
        }

        AuthResult locked = await _service.LoginAsync(new LoginRequest("admin@mct.local", "WrongPass123!"));
        Assert.False(locked.Succeeded);
        Assert.Equal(AuthFailureReason.AccountLocked, locked.FailureReason);
        Assert.Equal(_clock.GetUtcNow().AddMinutes(15), locked.LockedUntil);
        Assert.Contains("15", locked.Message);

        _clock.Advance(TimeSpan.FromMinutes(5));
        AuthResult duringLock = await _service.LoginAsync(new LoginRequest("admin@mct.local", "CorrectPass123!"));
        Assert.False(duringLock.Succeeded);
        Assert.Equal(AuthFailureReason.AccountLocked, duringLock.FailureReason);
        Assert.Contains("10", duringLock.Message);

        await using (var db = CreateContext())
        {
            var reloaded = await db.Employees.SingleAsync(e => e.EmployeeId == admin.EmployeeId);
            Assert.Equal(5, reloaded.FailedLoginAttempts);
            int lockAudits = await db.AuditLogs.CountAsync(a => a.Action == "LOGIN_LOCKED");
            Assert.Equal(1, lockAudits);
        }

        _clock.Advance(TimeSpan.FromMinutes(11));
        AuthResult freshFail = await _service.LoginAsync(new LoginRequest("admin@mct.local", "WrongPass123!"));
        Assert.Equal(AuthFailureReason.InvalidCredentials, freshFail.FailureReason);

        await using (var db = CreateContext())
        {
            var reloaded = await db.Employees.SingleAsync(e => e.EmployeeId == admin.EmployeeId);
            Assert.Equal(1, reloaded.FailedLoginAttempts);
            Assert.Null(reloaded.LockedUntil);
        }

        AuthResult success = await _service.LoginAsync(new LoginRequest("admin@mct.local", "CorrectPass123!"));
        Assert.True(success.Succeeded);

        await using (var db = CreateContext())
        {
            var reloaded = await db.Employees.SingleAsync(e => e.EmployeeId == admin.EmployeeId);
            Assert.Equal(0, reloaded.FailedLoginAttempts);
            Assert.Null(reloaded.LockedUntil);
        }
    }

    [Fact]
    public async Task LoginAsync_AntiEnumeration_ReturnsGenericErrorForUnknownEmployeeOrInactive()
    {
        await SeedEmployeeAsync("employee@mct.local", null, role: AuthRepository.RoleEmployee, status: "ACTIVE", code: "EMP-001");
        await SeedEmployeeAsync("inactive@mct.local", "CorrectPass123!", role: AuthRepository.RoleAdmin, status: "INACTIVE", code: "ADMIN-002");

        AuthResult unknown = await _service.LoginAsync(new LoginRequest("nobody@mct.local", "CorrectPass123!"));
        AuthResult regularEmp = await _service.LoginAsync(new LoginRequest("employee@mct.local", "CorrectPass123!"));
        AuthResult inactive = await _service.LoginAsync(new LoginRequest("inactive@mct.local", "CorrectPass123!"));

        foreach (AuthResult res in new[] { unknown, regularEmp, inactive })
        {
            Assert.False(res.Succeeded);
            Assert.Equal(AuthFailureReason.InvalidCredentials, res.FailureReason);
            Assert.Equal(AuthenticationService.InvalidCredentialsMessage, res.Message);
            Assert.Null(res.SessionToken);
        }

        await using var db = CreateContext();
        Assert.Equal(0, await db.AuthSessions.CountAsync());
    }

    [Fact]
    public async Task LoginAsync_BackfillsAuthUserIdOnFirstLogin_AndRejectsMismatchedAuthUserId()
    {
        var admin = await SeedEmployeeAsync("admin@mct.local", "ValidPass123!", linkAuthUserId: false);
        Assert.Null(admin.AuthUserId);

        AuthResult result = await _service.LoginAsync(new LoginRequest("admin@mct.local", "ValidPass123!"));
        Assert.True(result.Succeeded);

        await using (var db = CreateContext())
        {
            var reloaded = await db.Employees.SingleAsync(e => e.EmployeeId == admin.EmployeeId);
            Assert.NotNull(reloaded.AuthUserId);
        }

        // Mismatched auth_user_id must fail closed
        await using (var db = CreateContext())
        {
            var reloaded = await db.Employees.SingleAsync(e => e.EmployeeId == admin.EmployeeId);
            reloaded.AuthUserId = Guid.NewGuid();
            await db.SaveChangesAsync();
        }

        AuthResult mismatch = await _service.LoginAsync(new LoginRequest("admin@mct.local", "ValidPass123!"));
        Assert.False(mismatch.Succeeded);
        Assert.Equal(AuthFailureReason.InvalidCredentials, mismatch.FailureReason);
    }

    [Fact]
    public async Task LoginAsync_FailsClosedOnDatabaseExceptionOrAuditWriteFailureOrSupabaseUnavailable()
    {
        var failingRepo = new ThrowingAuthRepository(new TimeoutException("DB offline"));
        var offlineService = new AuthenticationService(failingRepo, _sessionRepo, _auditRepo, _clock, new AuthSecurityOptions(), _supabaseAuth);

        AuthResult dbFail = await offlineService.LoginAsync(new LoginRequest("admin@mct.local", "ValidPass123!"));
        Assert.False(dbFail.Succeeded);
        Assert.Equal(AuthFailureReason.DatabaseUnavailable, dbFail.FailureReason);
        Assert.Null(dbFail.SessionToken);

        await SeedEmployeeAsync("admin@mct.local", "ValidPass123!");
        _supabaseAuth.SimulateUnavailable = true;
        AuthResult supaDown = await _service.LoginAsync(new LoginRequest("admin@mct.local", "ValidPass123!"));
        Assert.False(supaDown.Succeeded);
        Assert.Equal(AuthFailureReason.DatabaseUnavailable, supaDown.FailureReason);
        _supabaseAuth.SimulateUnavailable = false;

        var failingAuditService = new AuthenticationService(_authRepo, _sessionRepo, new ThrowingAuditLogRepository(), _clock, new AuthSecurityOptions(), _supabaseAuth);
        AuthResult auditFail = await failingAuditService.LoginAsync(new LoginRequest("admin@mct.local", "ValidPass123!"));
        Assert.False(auditFail.Succeeded);
        Assert.Equal(AuthFailureReason.DatabaseUnavailable, auditFail.FailureReason);

        await using var db = CreateContext();
        Assert.Equal(0, await db.AuthSessions.CountAsync());
    }

    [Fact]
    public async Task SessionLifecycle_HeartbeatRefreshAndWakeFromSleepExpirationWork()
    {
        await SeedEmployeeAsync("admin@mct.local", "ValidPass123!");
        AuthResult login = await _service.LoginAsync(new LoginRequest("admin@mct.local", "ValidPass123!"));
        Assert.True(login.Succeeded);
        string token = login.SessionToken!;

        string? expiredMessage = null;
        using var monitor = new InactivitySessionMonitor(_service, () => token, _clock, new AuthSecurityOptions());
        monitor.SessionExpired += (_, msg) => expiredMessage = msg;

        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(monitor.RecordUserInput(InactivitySessionMonitor.WM_MOUSEMOVE, 0x00100020));
        DateTimeOffset afterFirstMove = monitor.LastInputUtc;
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.False(monitor.RecordUserInput(InactivitySessionMonitor.WM_MOUSEMOVE, 0x00100020));
        Assert.Equal(afterFirstMove, monitor.LastInputUtc);

        _clock.Advance(TimeSpan.FromMinutes(4));
        Assert.True(monitor.RecordUserInput(InactivitySessionMonitor.WM_KEYDOWN, 0));
        await monitor.EvaluateTickAsync();

        SessionStatusResult status = await _service.ValidateSessionAsync(token);
        Assert.True(status.IsActive);
        Assert.Equal(_clock.GetUtcNow().AddHours(2), status.ExpiresAt);
        Assert.Null(expiredMessage);

        DateTimeOffset beforeSleepInput = monitor.LastInputUtc;
        _clock.Advance(TimeSpan.FromHours(2));
        Assert.False(monitor.RecordUserInput(InactivitySessionMonitor.WM_MOUSEMOVE, 0x00990099));
        Assert.Equal(beforeSleepInput, monitor.LastInputUtc);

        await monitor.EvaluateTickAsync();
        Assert.True(monitor.IsExpired);
        Assert.NotNull(expiredMessage);

        SessionStatusResult afterExpiry = await _service.ValidateSessionAsync(token);
        Assert.False(afterExpiry.IsActive);
        Assert.Equal(SessionStatusReason.NotFound, afterExpiry.Reason);

        await _service.LogoutAsync(token, isInactivityTimeout: true);
        await using var db = CreateContext();
        Assert.Equal(0, await db.AuthSessions.CountAsync());
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == "SESSION_EXPIRED"));
    }

    [Fact]
    public async Task LogoutAsync_RevokesAllEmployeeSessionsAndWritesLogoutAudit()
    {
        var admin = await SeedEmployeeAsync("admin@mct.local", "ValidPass123!");

        AuthResult login1 = await _service.LoginAsync(new LoginRequest("admin@mct.local", "ValidPass123!"), "PC-1");
        AuthResult login2 = await _service.LoginAsync(new LoginRequest("admin@mct.local", "ValidPass123!"), "PC-2");
        Assert.True(login1.Succeeded);
        Assert.True(login2.Succeeded);

        await _service.LogoutAsync(login1.SessionToken!, isInactivityTimeout: false);

        Assert.Equal(SessionStatusReason.NotFound, (await _service.ValidateSessionAsync(login1.SessionToken!)).Reason);
        Assert.Equal(SessionStatusReason.NotFound, (await _service.ValidateSessionAsync(login2.SessionToken!)).Reason);

        await using var db = CreateContext();
        Assert.Equal(0, await db.AuthSessions.CountAsync());
        Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.Action == "LOGIN_SUCCESS"));
        var logoutAudit = await db.AuditLogs.SingleAsync(a => a.Action == "LOGOUT");
        Assert.Equal("AUTH", logoutAudit.Module);
        Assert.Equal("auth_sessions", logoutAudit.TableName);
        Assert.Equal(admin.EmployeeId, logoutAudit.EmployeeId);
        Assert.Equal(admin.CompanyId, logoutAudit.CompanyId);
    }

    [Fact]
    public async Task DatabaseSeeder_SeedAdminAsync_NormalizesEmailAndLinksAuthUserId()
    {
        await SeedEmployeeAsync("admin@mct.local", null);
        Guid authId = Guid.NewGuid();

        EmployeeEntity seeded = await DatabaseSeeder.SeedAdminAsync(
            "Payroll Admin",
            "  ADMIN@MCT.LOCAL ",
            authUserId: authId,
            contextFactory: CreateContext);

        Assert.Equal(authId, seeded.AuthUserId);
        Assert.Equal("admin@mct.local", seeded.EmployeeEmail);
    }

    private sealed class FakeTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public FakeTimeProvider(DateTimeOffset startUtc) => _utcNow = startUtc;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private sealed class ThrowingAuthRepository : IAuthRepository
    {
        private readonly Exception _ex;

        public ThrowingAuthRepository(Exception ex) => _ex = ex;

        public Task<EmployeeEntity?> FindByEmailAsync(string normalizedEmail, CancellationToken ct = default) =>
            Task.FromException<EmployeeEntity?>(_ex);

        public Task<FailedAttemptUpdateResult> RecordFailedAttemptAsync(
            long employeeId, DateTimeOffset now, int maxAttempts, TimeSpan lockDuration, CancellationToken ct = default) =>
            Task.FromException<FailedAttemptUpdateResult>(_ex);

        public Task<bool> RecordSuccessfulLoginAsync(
            long employeeId, DateTimeOffset now, Guid? authUserId = null, CancellationToken ct = default) =>
            Task.FromException<bool>(_ex);

        public Task<bool> CompleteFirstLoginPasswordChangeAsync(
            long employeeId, DateTimeOffset now, Guid? authUserId = null, CancellationToken ct = default) =>
            Task.FromException<bool>(_ex);
    }

    private sealed class ThrowingAuditLogRepository : IAuditLogRepository
    {
        public Task WriteAsync(AuditLogEntity entry, CancellationToken ct = default) =>
            Task.FromException(new InvalidOperationException("Audit table unavailable"));
    }
}
