using System.Net;
using System.Text;
using System.Windows.Forms;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Admin;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Email;

namespace MCT.PayrollAttendance.Tests;

public sealed class CreateUserAccountTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<PayrollDbContext> _dbOptions;
    private readonly MutableClock _clock;
    private readonly FakeSupabaseAuthClient _supabaseAuth;
    private readonly StubEmailService _emailService;
    private readonly AuthenticationService _authService;
    private readonly AuthorizationService _authzService;
    private readonly CompanyService _companyService;

    public CreateUserAccountTests()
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

        _clock = new MutableClock(new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero));
        var authRepo = new AuthRepository(CreateContext);
        var sessionRepo = new SessionRepository(CreateContext);
        var auditRepo = new AuditLogRepository(CreateContext);
        _supabaseAuth = new FakeSupabaseAuthClient();
        _emailService = new StubEmailService();
        _authService = new AuthenticationService(authRepo, sessionRepo, auditRepo, _clock, new AuthSecurityOptions(), _supabaseAuth);
        _authzService = new AuthorizationService(CreateContext, auditRepo, _clock);
        _companyService = new CompanyService(_authzService, CreateContext, _clock);
    }

    private PayrollDbContext CreateContext() => DbContextFactory.Create(_dbOptions);

    public void Dispose() => _connection.Dispose();

    private UserAccountService CreateUserService(ISecurePasswordGenerator? generator = null, ISupabaseAuthClient? authClient = null) =>
        new(
            _authzService,
            CreateContext,
            _clock,
            authClient ?? _supabaseAuth,
            () => "fake-admin-jwt",
            _emailService,
            generator ?? new SecurePasswordGenerator());

    private async Task<(EmployeeEntity Admin, string Token)> SeedAdminAndLoginAsync()
    {
        const string email = "admin@mct.local";
        const string password = "AdminPassword123!";
        Guid authId = _supabaseAuth.Register(email, password);

        await using var db = CreateContext();
        var admin = new EmployeeEntity
        {
            EmployeeCode = "ADM-001",
            EmployeeName = "System Admin",
            EmployeeEmail = email,
            Status = "ACTIVE",
            Role = AuthRepository.RoleAdmin,
            AuthUserId = authId,
            MustChangePassword = false,
            CreatedAt = _clock.GetUtcNow(),
            UpdatedAt = _clock.GetUtcNow()
        };
        db.Employees.Add(admin);
        await db.SaveChangesAsync();

        var login = await _authService.LoginAsync(new LoginRequest(email, password));
        Assert.True(login.Succeeded);
        return (admin, login.SessionToken!);
    }

    [Fact]
    public void SecurePasswordGenerator_Generates12CharComplexPassword_ExcludingAmbiguousChars()
    {
        var generator = new SecurePasswordGenerator();
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnopqrstuvwxyz";
        const string digits = "23456789";
        const string symbols = "!@#$%^&*-_=+?";
        const string excluded = "0O1lI";

        for (int i = 0; i < 50; i++)
        {
            string pw = generator.Generate();
            Assert.Equal(12, pw.Length);
            Assert.Contains(pw, c => upper.Contains(c));
            Assert.Contains(pw, c => lower.Contains(c));
            Assert.Contains(pw, c => digits.Contains(c));
            Assert.Contains(pw, c => symbols.Contains(c));
            Assert.DoesNotContain(pw, c => excluded.Contains(c));
        }
    }

    [Fact]
    public async Task CreateAsync_ActiveSupervisor_GeneratesPassword_Sets72hExpiry_AndSendsHtmlEmail()
    {
        var (_, adminToken) = await SeedAdminAndLoginAsync();
        var company = (await _companyService.CreateAsync(adminToken, "MCT Holdings")).Data!;
        var service = CreateUserService(new FixedGenerator("Ab3!Xy7@Pq9#"));

        var result = await service.CreateAsync(adminToken, new CreateUserRequest(
            null,
            "Jane <Admin> Doe",
            "Jane.Doe@mct.local",
            "SUPERVISOR",
            [company.CompanyId],
            IsActive: true,
            BasicSalary: 25000m));

        Assert.True(result.IsSuccess);
        Assert.True(result.Data!.MustChangePassword);
        Assert.Equal(_clock.GetUtcNow().AddHours(72), result.Data.TempPasswordExpiresAt);

        Assert.Single(_emailService.SentMessages);
        EmailMessage sent = _emailService.SentMessages[0];
        Assert.Equal("jane.doe@mct.local", sent.ToEmail);
        Assert.Equal("Jane <Admin> Doe", sent.ToName);
        Assert.True(sent.IsHtml);
        Assert.Contains("Ab3!Xy7@Pq9#", sent.Body);
        Assert.Contains("Jane &lt;Admin&gt; Doe", sent.Body);
        Assert.Contains("72 hours", sent.Body);

        await using var db = CreateContext();
        var audit = await db.AuditLogs
            .FirstAsync(a => a.Module == UserAccountService.AuditModuleUser && a.Action == "CREATE");
        Assert.DoesNotContain("Ab3!Xy7@Pq9#", audit.NewValues);
    }

    [Fact]
    public async Task CreateAsync_EmailSendFails_RollsBackEmployeeAndAuthUser_AndReturnsConflict()
    {
        var (_, adminToken) = await SeedAdminAndLoginAsync();
        var company = (await _companyService.CreateAsync(adminToken, "MCT Holdings")).Data!;
        _emailService.ShouldFail = true;
        var service = CreateUserService(new FixedGenerator("Ab3!Xy7@Pq9#"));

        var result = await service.CreateAsync(adminToken, new CreateUserRequest(
            null,
            "Failed Email User",
            "fail@mct.local",
            "SUPERVISOR",
            [company.CompanyId],
            IsActive: true,
            BasicSalary: 25000m));

        Assert.False(result.IsSuccess);
        Assert.Equal(ServiceErrorCode.Conflict, result.ErrorCode);

        await using var db = CreateContext();
        Assert.False(await db.Employees.AnyAsync(e => e.EmployeeEmail == "fail@mct.local"));
        Assert.False(await db.AuditLogs.AnyAsync(a => a.Action == "AUTH_ROLLBACK_FAILED"));

        var signIn = await _supabaseAuth.SignInWithPasswordAsync("fail@mct.local", "Ab3!Xy7@Pq9#");
        Assert.False(signIn.Succeeded);
    }

    [Fact]
    public async Task CreateAsync_EmailSendAndAuthCleanupFail_LogsAuthRollbackFailedAudit()
    {
        var (_, adminToken) = await SeedAdminAndLoginAsync();
        var company = (await _companyService.CreateAsync(adminToken, "MCT Holdings")).Data!;
        _emailService.ShouldFail = true;
        var failingDeleteClient = new FailDeleteAuthClient(_supabaseAuth);
        var service = CreateUserService(new FixedGenerator("Ab3!Xy7@Pq9#"), failingDeleteClient);

        var result = await service.CreateAsync(adminToken, new CreateUserRequest(
            null,
            "Orphan Cleanup User",
            "orphan@mct.local",
            "SUPERVISOR",
            [company.CompanyId],
            IsActive: true,
            BasicSalary: 25000m));

        Assert.False(result.IsSuccess);
        Assert.Equal(ServiceErrorCode.Conflict, result.ErrorCode);

        await using var db = CreateContext();
        var rollbackAudit = await db.AuditLogs.FirstOrDefaultAsync(a => a.Action == "AUTH_ROLLBACK_FAILED");
        Assert.NotNull(rollbackAudit);
        Assert.Equal(UserAccountService.AuditModuleUser, rollbackAudit!.Module);
        Assert.Equal("employees", rollbackAudit.TableName);
    }

    [Fact]
    public async Task CreateAsync_InactiveAccount_SkipsEmailCheck_SetsNullExpiry_AndSendsNoEmail()
    {
        var (_, adminToken) = await SeedAdminAndLoginAsync();
        _emailService.IsConfigured = false;
        var service = CreateUserService();

        var result = await service.CreateAsync(adminToken, new CreateUserRequest(
            null,
            "Inactive Supervisor",
            "inactive@mct.local",
            "SUPERVISOR",
            [],
            IsActive: false,
            BasicSalary: 25000m));

        Assert.True(result.IsSuccess);
        Assert.Equal("INACTIVE", result.Data!.Status);
        Assert.True(result.Data.MustChangePassword);
        Assert.Null(result.Data.TempPasswordExpiresAt);
        Assert.Empty(_emailService.SentMessages);
    }

    [Fact]
    public async Task LoginAsync_FirstLoginWithin72h_RequiresPasswordChange_AndRotationCompletesSession()
    {
        var (_, adminToken) = await SeedAdminAndLoginAsync();
        var company = (await _companyService.CreateAsync(adminToken, "MCT Holdings")).Data!;
        const string tempPw = "Ab3!Xy7@Pq9#";
        var service = CreateUserService(new FixedGenerator(tempPw));

        var created = await service.CreateAsync(adminToken, new CreateUserRequest(
            null, "New Sup", "newsup@mct.local", "SUPERVISOR", [company.CompanyId], IsActive: true, BasicSalary: 25000m));
        Assert.True(created.IsSuccess);

        // First sign-in returns MustChangePassword with no auth_sessions row
        var firstLogin = await _authService.LoginAsync(new LoginRequest("newsup@mct.local", tempPw));
        Assert.False(firstLogin.Succeeded);
        Assert.Equal(AuthFailureReason.MustChangePassword, firstLogin.FailureReason);
        Assert.NotNull(firstLogin.SupabaseAccessToken);

        await using (var db = CreateContext())
        {
            Assert.False(await db.AuthSessions.AnyAsync(s => s.EmployeeId == created.Data!.EmployeeId));
        }

        // Reject same password or weak password
        var samePw = await _authService.CompleteFirstLoginPasswordChangeAsync(
            "newsup@mct.local", firstLogin.SupabaseAccessToken!, tempPw, tempPw);
        Assert.False(samePw.Succeeded);
        Assert.Equal(AuthFailureReason.ValidationFailed, samePw.FailureReason);

        // Complete password change with valid new password
        var completed = await _authService.CompleteFirstLoginPasswordChangeAsync(
            "newsup@mct.local", firstLogin.SupabaseAccessToken!, tempPw, "MyNewPass99!");
        Assert.True(completed.Succeeded);
        Assert.NotNull(completed.SessionToken);

        // Old temp password no longer works
        var oldPwLogin = await _authService.LoginAsync(new LoginRequest("newsup@mct.local", tempPw));
        Assert.False(oldPwLogin.Succeeded);
        Assert.Equal(AuthFailureReason.InvalidCredentials, oldPwLogin.FailureReason);

        // New password signs in directly
        var newPwLogin = await _authService.LoginAsync(new LoginRequest("newsup@mct.local", "MyNewPass99!"));
        Assert.True(newPwLogin.Succeeded);

        // Resend credentials is now rejected because MustChangePassword is false
        var resendAfterSetup = await service.ResendTemporaryCredentialsAsync(adminToken, created.Data!.EmployeeId);
        Assert.False(resendAfterSetup.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, resendAfterSetup.ErrorCode);
    }

    [Fact]
    public async Task LoginAsync_ExpiredTempPassword_BlocksSignIn_UntilAdminResendsCredentials()
    {
        var (_, adminToken) = await SeedAdminAndLoginAsync();
        var company = (await _companyService.CreateAsync(adminToken, "MCT Holdings")).Data!;
        var generator = new SequenceGenerator("FirstPw123!@", "SecondPw456#");
        var service = CreateUserService(generator);

        var created = await service.CreateAsync(adminToken, new CreateUserRequest(
            null, "Expiring Sup", "exp@mct.local", "SUPERVISOR", [company.CompanyId], IsActive: true, BasicSalary: 25000m));
        Assert.True(created.IsSuccess);

        // Advance clock past 72 hours (and re-authenticate admin since admin's 2h session also expired)
        _clock.Advance(TimeSpan.FromHours(73));

        var expiredLogin = await _authService.LoginAsync(new LoginRequest("exp@mct.local", "FirstPw123!@"));
        Assert.False(expiredLogin.Succeeded);
        Assert.Equal(AuthFailureReason.TempPasswordExpired, expiredLogin.FailureReason);

        var refreshedAdminLogin = await _authService.LoginAsync(new LoginRequest("admin@mct.local", "AdminPassword123!"));
        Assert.True(refreshedAdminLogin.Succeeded);

        // Admin resends credentials
        var resent = await service.ResendTemporaryCredentialsAsync(refreshedAdminLogin.SessionToken!, created.Data!.EmployeeId);
        Assert.True(resent.IsSuccess);
        Assert.Equal(_clock.GetUtcNow().AddHours(72), resent.Data!.TempPasswordExpiresAt);
        Assert.Equal(2, _emailService.SentMessages.Count);

        // New temporary password works for first-login rotation
        var retryLogin = await _authService.LoginAsync(new LoginRequest("exp@mct.local", "SecondPw456#"));
        Assert.False(retryLogin.Succeeded);
        Assert.Equal(AuthFailureReason.MustChangePassword, retryLogin.FailureReason);
    }

    [Fact]
    public async Task CreateAsync_DatabaseException_CleansUpSupabaseAuthAndReturnsStructuredConflict()
    {
        var (_, adminToken) = await SeedAdminAndLoginAsync();
        var company = (await _companyService.CreateAsync(adminToken, "MCT Holdings")).Data!;
        var pgException = new PostgresException(
            messageText: "column \"must_change_password\" of relation \"employees\" does not exist",
            severity: "ERROR",
            invariantSeverity: "ERROR",
            sqlState: PostgresErrorCodes.UndefinedColumn);

        var throwingOptions = new DbContextOptionsBuilder<PayrollDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(new ThrowingSaveInterceptor(new DbUpdateException("Save failed", pgException)))
            .Options;
        var throwingFactory = () => DbContextFactory.Create(throwingOptions);
        var service = new UserAccountService(
            _authzService,
            throwingFactory,
            _clock,
            _supabaseAuth,
            () => "fake-admin-jwt",
            _emailService,
            new FixedGenerator("Ab3!Xy7@Pq9#"));

        var result = await service.CreateAsync(adminToken, new CreateUserRequest(
            "SUP-901",
            "DB Failure User",
            "dbfail@mct.local",
            "SUPERVISOR",
            [company.CompanyId],
            IsActive: true,
            BasicSalary: 25000m));

        Assert.False(result.IsSuccess);
        Assert.Equal(ServiceErrorCode.Conflict, result.ErrorCode);
        Assert.Contains("migration", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("must_change_password", result.Message, StringComparison.OrdinalIgnoreCase);

        // Supabase Auth user was cleaned up
        var signIn = await _supabaseAuth.SignInWithPasswordAsync("dbfail@mct.local", "Ab3!Xy7@Pq9#");
        Assert.False(signIn.Succeeded);
    }

    [Fact]
    public async Task CreateAsync_DatabaseExceptionAndAuthCleanupFails_LogsAuthRollbackFailedAudit()
    {
        var (_, adminToken) = await SeedAdminAndLoginAsync();
        var company = (await _companyService.CreateAsync(adminToken, "MCT Holdings")).Data!;
        var timeoutOptions = new DbContextOptionsBuilder<PayrollDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(new ThrowingSaveInterceptor(new TimeoutException("DB timed out")))
            .Options;
        int createCalls = 0;
        Func<PayrollDbContext> contextFactory = () =>
        {
            createCalls++;
            return createCalls == 1
                ? DbContextFactory.Create(timeoutOptions)
                : CreateContext();
        };

        var service = new UserAccountService(
            _authzService,
            contextFactory,
            _clock,
            new FailDeleteAuthClient(_supabaseAuth),
            () => "fake-admin-jwt",
            _emailService,
            new FixedGenerator("Ab3!Xy7@Pq9#"));

        var result = await service.CreateAsync(adminToken, new CreateUserRequest(
            null,
            "Timeout User",
            "timeout@mct.local",
            "SUPERVISOR",
            [company.CompanyId],
            IsActive: true,
            BasicSalary: 25000m));

        Assert.False(result.IsSuccess);
        Assert.Equal(ServiceErrorCode.Conflict, result.ErrorCode);
        Assert.Contains("timeout", result.Message, StringComparison.OrdinalIgnoreCase);

        await using var db = CreateContext();
        var rollbackAudit = await db.AuditLogs.FirstOrDefaultAsync(a => a.Action == "AUTH_ROLLBACK_FAILED");
        Assert.NotNull(rollbackAudit);
        Assert.Equal(UserAccountService.AuditModuleUser, rollbackAudit!.Module);
        Assert.Equal("employees", rollbackAudit.TableName);
    }

    [Fact]
    public async Task SupabaseAuthClient_CreateUserAsync_ExtractsNestedDetailAndTruncatesLongErrors()
    {
        var options = new SupabaseAuthOptions
        {
            SupabaseUrl = "https://example.supabase.co",
            PublishableKey = "sb_publishable_test_key",
            AdminFunctionUrl = "https://example.supabase.co/functions/v1/manage-auth-user",
            TimeoutMs = 5000
        };

        // Nested detail.msg takes precedence over generic top-level error
        string nestedJson = """{"error":"Auth admin failed","detail":{"msg":"A user with this email address has already been registered"}}""";
        using var nestedHttp = new HttpClient(new StubHttpHandler(HttpStatusCode.BadRequest, nestedJson));
        var nestedClient = new SupabaseAuthClient(() => options, nestedHttp);

        var nestedResult = await nestedClient.CreateUserAsync(
            "admin-jwt", "dup@mct.local", "Ab3!Xy7@Pq9#", "SUPERVISOR", "Dup User", true);

        Assert.False(nestedResult.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, nestedResult.ErrorCode);
        Assert.Equal("A user with this email address has already been registered", nestedResult.Message);

        // Long string detail is truncated to 300 characters
        string longDetail = new('x', 400);
        string longJson = $"{{\"error\":\"Generic\",\"detail\":\"{longDetail}\"}}";
        using var longHttp = new HttpClient(new StubHttpHandler(HttpStatusCode.InternalServerError, longJson));
        var longClient = new SupabaseAuthClient(() => options, longHttp);

        var longResult = await longClient.CreateUserAsync(
            "admin-jwt", "long@mct.local", "Ab3!Xy7@Pq9#", "SUPERVISOR", "Long User", true);

        Assert.False(longResult.IsSuccess);
        Assert.Equal(ServiceErrorCode.Conflict, longResult.ErrorCode);
        Assert.Equal(300, longResult.Message.Length);

        // Empty body falls back to HTTP status
        using var emptyHttp = new HttpClient(new StubHttpHandler(HttpStatusCode.BadGateway, string.Empty));
        var emptyClient = new SupabaseAuthClient(() => options, emptyHttp);

        var emptyResult = await emptyClient.CreateUserAsync(
            "admin-jwt", "empty@mct.local", "Ab3!Xy7@Pq9#", "SUPERVISOR", "Empty User", true);

        Assert.False(emptyResult.IsSuccess);
        Assert.Equal("HTTP 502", emptyResult.Message);
    }

    [Fact]
    public void UserCreatedSuccessModal_DisplaysAccountSummaryAndDeliveryState_WithoutPassword()
    {
        var expiresAt = new DateTimeOffset(2026, 12, 26, 10, 30, 0, TimeSpan.Zero);
        var activeUser = new UserAccountDto(
            EmployeeId: 42,
            EmployeeCode: "SUP-007",
            FullName: "Maria Santos",
            Email: "maria.santos@mct.local",
            Role: "SUPERVISOR",
            Status: "ACTIVE",
            AssignedCompanies: [new AssignedCompanyInfo(1, "MCT Holdings")],
            LastLoginAt: null,
            CreatedAt: _clock.GetUtcNow(),
            UpdatedAt: _clock.GetUtcNow(),
            MustChangePassword: true,
            TempPasswordExpiresAt: expiresAt);

        using (var activeModal = new UserCreatedSuccessModal(activeUser))
        {
            string allText = CollectControlText(activeModal);
            Assert.Contains("Maria Santos", allText);
            Assert.Contains("SUP-007", allText);
            Assert.Contains("maria.santos@mct.local", allText);
            Assert.Contains("Supervisor", allText);
            Assert.Contains("Active", allText);
            Assert.Contains("2026-12-26 10:30 UTC", allText);
            Assert.DoesNotContain("Ab3!Xy7@Pq9#", allText);
        }

        var inactiveAdmin = new UserAccountDto(
            EmployeeId: 43,
            EmployeeCode: "ADM-002",
            FullName: "Carlos Reyes",
            Email: "carlos.reyes@mct.local",
            Role: "ADMIN",
            Status: "INACTIVE",
            AssignedCompanies: [],
            LastLoginAt: null,
            CreatedAt: _clock.GetUtcNow(),
            UpdatedAt: _clock.GetUtcNow(),
            MustChangePassword: true,
            TempPasswordExpiresAt: null);

        using (var inactiveModal = new UserCreatedSuccessModal(inactiveAdmin))
        {
            string allText = CollectControlText(inactiveModal);
            Assert.Contains("Carlos Reyes", allText);
            Assert.Contains("ADM-002", allText);
            Assert.Contains("carlos.reyes@mct.local", allText);
            Assert.Contains("Admin", allText);
            Assert.Contains("Inactive", allText);
            Assert.Contains("no welcome email was sent yet", allText, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string CollectControlText(Control root)
    {
        var sb = new StringBuilder();
        void Walk(Control c)
        {
            if (!string.IsNullOrWhiteSpace(c.Text))
            {
                sb.AppendLine(c.Text);
            }
            foreach (Control child in c.Controls)
            {
                Walk(child);
            }
        }
        Walk(root);
        return sb.ToString();
    }

    private sealed class ThrowingSaveInterceptor(Exception exceptionToThrow) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
            => throw exceptionToThrow;
    }

    private sealed class StubHttpHandler(HttpStatusCode statusCode, string responseBody) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
            };
            return Task.FromResult(response);
        }
    }

    private sealed class StubEmailService : IEmailService
    {
        public bool IsConfigured { get; set; } = true;
        public bool ShouldFail { get; set; }
        public List<EmailMessage> SentMessages { get; } = [];

        public Task<ServiceResult<bool>> SendAsync(EmailMessage message, CancellationToken ct = default)
        {
            if (ShouldFail)
            {
                return Task.FromResult(ServiceResult<bool>.Fail(ServiceErrorCode.Conflict, "Relay failed."));
            }

            SentMessages.Add(message);
            return Task.FromResult(ServiceResult<bool>.Ok(true));
        }
    }

    private sealed class FixedGenerator(string pw) : ISecurePasswordGenerator
    {
        public string Generate() => pw;
    }

    private sealed class SequenceGenerator(params string[] values) : ISecurePasswordGenerator
    {
        private int _index;
        public string Generate() => values[Math.Min(_index++, values.Length - 1)];
    }

    private sealed class FailDeleteAuthClient(ISupabaseAuthClient inner) : ISupabaseAuthClient
    {
        public Task<SupabaseSignInResult> SignInWithPasswordAsync(string email, string password, CancellationToken ct = default)
            => inner.SignInWithPasswordAsync(email, password, ct);
        public Task<SupabaseSignInResult> RefreshSessionAsync(string refreshToken, CancellationToken ct = default)
            => inner.RefreshSessionAsync(refreshToken, ct);
        public Task<ServiceResult<bool>> SendPasswordRecoveryAsync(string email, CancellationToken ct = default)
            => inner.SendPasswordRecoveryAsync(email, ct);
        public Task<ServiceResult<bool>> UpdateOwnPasswordAsync(string userAccessToken, string newPassword, CancellationToken ct = default)
            => inner.UpdateOwnPasswordAsync(userAccessToken, newPassword, ct);
        public Task<ServiceResult<Guid>> CreateUserAsync(string adminAccessToken, string email, string password, string role, string fullName, bool isActive, CancellationToken ct = default)
            => inner.CreateUserAsync(adminAccessToken, email, password, role, fullName, isActive, ct);
        public Task<ServiceResult<bool>> UpdateUserAsync(string adminAccessToken, Guid authUserId, string? email, string? password, string? role, string? fullName, bool? isActive, CancellationToken ct = default)
            => inner.UpdateUserAsync(adminAccessToken, authUserId, email, password, role, fullName, isActive, ct);
        public Task<ServiceResult<bool>> DeleteUserAsync(string adminAccessToken, Guid authUserId, CancellationToken ct = default)
            => Task.FromResult(ServiceResult<bool>.Fail(ServiceErrorCode.Conflict, "Simulated delete failure."));
    }

    private sealed class MutableClock(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset _now = initial;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }
}
