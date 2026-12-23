using Microsoft.EntityFrameworkCore;
using Npgsql;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Utils;

namespace MCT.PayrollAttendance.Services.Auth;

public interface IAuthenticationService
{
    Task<AuthResult> LoginAsync(LoginRequest request, string? machineName = null, CancellationToken ct = default);

    Task<SessionStatusResult> ValidateSessionAsync(string rawSessionToken, CancellationToken ct = default);

    Task<SessionStatusResult> RefreshSessionAsync(string rawSessionToken, CancellationToken ct = default);

    Task LogoutAsync(string rawSessionToken, bool isInactivityTimeout = false, CancellationToken ct = default);
}

/// <summary>
/// Application service enforcing authentication, lockout, session lifecycle, and audit logging.
/// </summary>
public sealed class AuthenticationService : IAuthenticationService
{
    public const string AuditModuleAuth = "AUTH";
    public const string InvalidCredentialsMessage = "Invalid email address or password.";
    public const string DatabaseUnavailableMessage =
        "Unable to connect to the payroll database. Please verify the database service and connection settings, then try again.";

    private readonly IAuthRepository _authRepository;
    private readonly ISessionRepository _sessionRepository;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly IPasswordResetTokenRepository? _passwordResetTokenRepository;
    private readonly TimeProvider _timeProvider;
    private readonly AuthSecurityOptions _options;

    public AuthenticationService(
        IAuthRepository authRepository,
        ISessionRepository sessionRepository,
        IAuditLogRepository auditLogRepository,
        TimeProvider? timeProvider = null,
        AuthSecurityOptions? options = null,
        IPasswordResetTokenRepository? passwordResetTokenRepository = null)
    {
        _authRepository = authRepository ?? throw new ArgumentNullException(nameof(authRepository));
        _sessionRepository = sessionRepository ?? throw new ArgumentNullException(nameof(sessionRepository));
        _auditLogRepository = auditLogRepository ?? throw new ArgumentNullException(nameof(auditLogRepository));
        _passwordResetTokenRepository = passwordResetTokenRepository;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _options = options ?? new AuthSecurityOptions();
    }

    public async Task<AuthResult> LoginAsync(
        LoginRequest request,
        string? machineName = null,
        CancellationToken ct = default)
    {
        AuthValidationResult validation = AuthInputValidator.ValidateLogin(request);
        if (!validation.IsValid)
        {
            return AuthResult.ValidationFailed(validation.Errors);
        }

        string normalizedEmail = request.Email!.Trim().ToLowerInvariant();
        string password = request.Password!;
        DateTimeOffset now = _timeProvider.GetUtcNow();

        try
        {
            EmployeeEntity? employee = await _authRepository.FindByEmailAsync(normalizedEmail, ct);

            if (employee is null || !AuthRepository.IsEligibleForLogin(employee))
            {
                await Task.Run(() => PasswordHasher.VerifyDummyPassword(password), ct);

                await TryWriteAuditAsync(new AuditLogEntity
                {
                    EmployeeId = employee?.EmployeeId,
                    CompanyId = employee?.CompanyId,
                    Module = AuditModuleAuth,
                    Action = "LOGIN_FAILED",
                    TableName = "employees",
                    RecordId = employee?.EmployeeId,
                    NewValues = "{\"reason\":\"invalid_credentials\"}",
                    CreatedAt = now
                }, ct);

                return AuthResult.InvalidCredentials(InvalidCredentialsMessage);
            }

            if (employee.LockedUntil.HasValue && employee.LockedUntil.Value > now)
            {
                return BuildLockoutResult(employee.LockedUntil.Value, now);
            }

            (bool passwordValid, bool needsRehash) = await Task.Run(() =>
            {
                bool matched = PasswordHasher.VerifyPassword(password, employee.PasswordHash!, out bool rehash);
                return (matched, rehash);
            }, ct);

            if (!passwordValid)
            {
                FailedAttemptUpdateResult attempt = await _authRepository.RecordFailedAttemptAsync(
                    employee.EmployeeId,
                    now,
                    _options.MaxFailedAttempts,
                    _options.LockoutDuration,
                    ct);

                if (attempt.LockedUntil.HasValue && attempt.LockedUntil.Value > now)
                {
                    if (attempt.TransitionedToLocked)
                    {
                        await TryWriteAuditAsync(new AuditLogEntity
                        {
                            EmployeeId = employee.EmployeeId,
                            CompanyId = employee.CompanyId,
                            Module = AuditModuleAuth,
                            Action = "LOGIN_LOCKED",
                            TableName = "employees",
                            RecordId = employee.EmployeeId,
                            NewValues = $"{{\"failed_attempts\":{attempt.FailedAttempts}}}",
                            CreatedAt = now
                        }, ct);
                    }

                    return BuildLockoutResult(attempt.LockedUntil.Value, now);
                }

                await TryWriteAuditAsync(new AuditLogEntity
                {
                    EmployeeId = employee.EmployeeId,
                    CompanyId = employee.CompanyId,
                    Module = AuditModuleAuth,
                    Action = "LOGIN_FAILED",
                    TableName = "employees",
                    RecordId = employee.EmployeeId,
                    NewValues = $"{{\"failed_attempts\":{attempt.FailedAttempts}}}",
                    CreatedAt = now
                }, ct);

                return AuthResult.InvalidCredentials(InvalidCredentialsMessage);
            }

            string? upgradedHash = null;
            if (needsRehash)
            {
                upgradedHash = await Task.Run(() => PasswordHasher.HashPassword(password), ct);
            }

            bool recordedSuccess = await _authRepository.RecordSuccessfulLoginAsync(
                employee.EmployeeId,
                now,
                upgradedHash,
                ct);

            if (!recordedSuccess)
            {
                EmployeeEntity? refreshed = await _authRepository.FindByEmailAsync(normalizedEmail, ct);
                DateTimeOffset lockedUntil = refreshed?.LockedUntil ?? now.Add(_options.LockoutDuration);
                return BuildLockoutResult(lockedUntil, now);
            }

            string rawToken = TokenGenerator.GenerateToken();
            string tokenHash = TokenGenerator.ComputeSha256Hex(rawToken);
            string? sanitizedMachine = NormalizeMachineName(machineName);

            await TryCleanupStaleTokensAsync(now, ct);

            AuthSessionEntity session = await _sessionRepository.CreateAsync(new AuthSessionEntity
            {
                EmployeeId = employee.EmployeeId,
                TokenHash = tokenHash,
                MachineName = sanitizedMachine,
                CreatedAt = now,
                LastActivityAt = now,
                ExpiresAt = now.Add(_options.InactivityTimeout),
                RevokedAt = null
            }, ct);

            // Mandatory audit for LOGIN_SUCCESS: fail closed and delete session if audit write fails.
            try
            {
                await _auditLogRepository.WriteAsync(new AuditLogEntity
                {
                    EmployeeId = employee.EmployeeId,
                    CompanyId = employee.CompanyId,
                    Module = AuditModuleAuth,
                    Action = "LOGIN_SUCCESS",
                    TableName = "employees",
                    RecordId = employee.EmployeeId,
                    NewValues = $"{{\"session_id\":{session.SessionId}}}",
                    CreatedAt = now
                }, ct);
            }
            catch
            {
                await TryDeleteSessionSilentlyAsync(tokenHash, ct);
                return AuthResult.DatabaseUnavailable(
                    "Unable to record the sign in audit log. Please check the database connection and try again.");
            }

            IReadOnlyList<AssignedCompanyInfo> assignedCompanies = employee.EmployeeCompanies
                .Where(ec => ec.Company is not null && ec.Company.IsActive)
                .Select(ec => new AssignedCompanyInfo(ec.CompanyId, ec.Company!.CompanyName))
                .DistinctBy(c => c.CompanyId)
                .OrderBy(c => c.CompanyName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            IReadOnlyList<long> assignedCompanyIds = assignedCompanies
                .Select(c => c.CompanyId)
                .ToList();

            var user = new AuthenticatedUser(
                employee.EmployeeId,
                employee.EmployeeName,
                employee.EmployeeEmail!,
                employee.Role,
                employee.CompanyId,
                assignedCompanyIds,
                assignedCompanies);

            return AuthResult.Success(user, rawToken);
        }
        catch (Exception ex) when (IsDatabaseOrConfigException(ex))
        {
            if (ex is NpgsqlException or TimeoutException)
            {
                MCT.PayrollAttendance.Data.DbContextFactory.ResetCache();
            }

            return AuthResult.DatabaseUnavailable(DatabaseUnavailableMessage);
        }
    }

    public async Task<SessionStatusResult> ValidateSessionAsync(string rawSessionToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawSessionToken))
        {
            return SessionStatusResult.NotFound();
        }

        string tokenHash = TokenGenerator.ComputeSha256Hex(rawSessionToken);
        AuthSessionEntity? session = await _sessionRepository.GetByTokenHashAsync(tokenHash, ct);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        SessionStatusResult status = EvaluateSessionStatus(session, now);
        if (!status.IsActive && session is not null)
        {
            await TryDeleteSessionSilentlyAsync(tokenHash, ct);
        }

        return status;
    }

    public async Task<SessionStatusResult> RefreshSessionAsync(string rawSessionToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawSessionToken))
        {
            return SessionStatusResult.NotFound();
        }

        string tokenHash = TokenGenerator.ComputeSha256Hex(rawSessionToken);
        AuthSessionEntity? session = await _sessionRepository.GetByTokenHashAsync(tokenHash, ct);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        SessionStatusResult currentStatus = EvaluateSessionStatus(session, now);
        if (!currentStatus.IsActive || session is null)
        {
            if (session is not null)
            {
                await TryDeleteSessionSilentlyAsync(tokenHash, ct);
            }
            return currentStatus;
        }

        DateTimeOffset newExpiresAt = now.Add(_options.InactivityTimeout);
        bool refreshed = await _sessionRepository.RefreshActivityAsync(session.SessionId, now, newExpiresAt, ct);
        if (refreshed)
        {
            return SessionStatusResult.Active(newExpiresAt);
        }

        AuthSessionEntity? latest = await _sessionRepository.GetByTokenHashAsync(tokenHash, ct);
        SessionStatusResult latestStatus = EvaluateSessionStatus(latest, now);
        if (!latestStatus.IsActive && latest is not null)
        {
            await TryDeleteSessionSilentlyAsync(tokenHash, ct);
        }

        return latestStatus;
    }

    public async Task LogoutAsync(
        string rawSessionToken,
        bool isInactivityTimeout = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawSessionToken))
        {
            return;
        }

        string tokenHash = TokenGenerator.ComputeSha256Hex(rawSessionToken);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        AuthSessionEntity? session = await _sessionRepository.GetByTokenHashAsync(tokenHash, ct);
        if (session is null)
        {
            return;
        }

        bool wasNotRevoked = !session.RevokedAt.HasValue;

        await _sessionRepository.DeleteAllForEmployeeAsync(session.EmployeeId, ct);

        if (_passwordResetTokenRepository is not null)
        {
            await _passwordResetTokenRepository.DeleteAllForEmployeeAsync(session.EmployeeId, ct);
        }

        await TryCleanupStaleTokensAsync(now, ct);

        if (!wasNotRevoked)
        {
            return;
        }

        await TryWriteAuditAsync(new AuditLogEntity
        {
            EmployeeId = session.EmployeeId,
            CompanyId = session.Employee?.CompanyId,
            Module = AuditModuleAuth,
            Action = isInactivityTimeout ? "SESSION_EXPIRED" : "LOGOUT",
            TableName = "auth_sessions",
            RecordId = session.SessionId,
            NewValues = isInactivityTimeout
                ? "{\"reason\":\"inactivity_timeout\"}"
                : "{\"reason\":\"user_logout\"}",
            CreatedAt = now
        }, ct);
    }

    private static SessionStatusResult EvaluateSessionStatus(AuthSessionEntity? session, DateTimeOffset now)
    {
        if (session is null)
        {
            return SessionStatusResult.NotFound();
        }

        if (session.RevokedAt.HasValue)
        {
            return SessionStatusResult.Revoked();
        }

        if (session.ExpiresAt <= now)
        {
            return SessionStatusResult.Expired(session.ExpiresAt);
        }

        return SessionStatusResult.Active(session.ExpiresAt);
    }

    private static AuthResult BuildLockoutResult(DateTimeOffset lockedUntil, DateTimeOffset now)
    {
        int remainingMinutes = Math.Max(1, (int)Math.Ceiling((lockedUntil - now).TotalMinutes));
        string unit = remainingMinutes == 1 ? "minute" : "minutes";
        string message = $"Too many failed sign in attempts. Account is locked for {remainingMinutes} {unit}.";
        return AuthResult.AccountLocked(lockedUntil, message);
    }

    private static string? NormalizeMachineName(string? machineName)
    {
        string raw = string.IsNullOrWhiteSpace(machineName) ? Environment.MachineName : machineName;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string trimmed = raw.Trim();
        return trimmed.Length <= 100 ? trimmed : trimmed[..100];
    }

    private async Task TryWriteAuditAsync(AuditLogEntity entry, CancellationToken ct)
    {
        try
        {
            await _auditLogRepository.WriteAsync(entry, ct);
        }
        catch
        {
            // Non-blocking for failure/logout paths so primary auth response is preserved.
        }
    }

    private async Task TryDeleteSessionSilentlyAsync(string tokenHash, CancellationToken ct)
    {
        try
        {
            await _sessionRepository.DeleteByTokenHashAsync(tokenHash, ct);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private async Task TryCleanupStaleTokensAsync(DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            await _sessionRepository.DeleteExpiredOrRevokedAsync(now, ct);
            if (_passwordResetTokenRepository is not null)
            {
                await _passwordResetTokenRepository.DeleteExpiredOrRevokedAsync(now, ct);
            }
        }
        catch
        {
            // Non-blocking background cleanup.
        }
    }

    private static bool IsDatabaseOrConfigException(Exception ex) =>
        ex is NpgsqlException
        or TimeoutException
        or InvalidOperationException
        or ArgumentException
        or DbUpdateException;
}
