# 0002. Secure user login and authentication service (rationale)

## Context

> ⚠️ Premise note: Building custom authentication from scratch is usually a known failure pattern because password storage, session rotation, and lockout are easy to get wrong. Here, the application is a Windows Forms desktop app talking directly to a local or company hosted PostgreSQL database with an existing merged `employees` table (spec `0001`), and there is no web backend or hosted identity provider in the stack. Building a disciplined authentication service on top of .NET built in cryptography (`Rfc2898DeriveBytes.Pbkdf2`, `RandomNumberGenerator`, `SHA256`) and PostgreSQL is the right fit for this desktop architecture, provided every security invariant (fail closed, constant time checks, hashed tokens, persisted lockout, audit logs) is strictly enforced.

The current codebase has a partial login implementation split across `LoginForm.cs`, `AuthRepository.cs`, and `AppSession.cs`, with several critical gaps:

- **Fail open security bug**: `LoginForm.HandleSignIn` wraps database connectivity in a `try/catch` that silently allows entry into `MainForm` if PostgreSQL is unreachable or throws an exception.
- **No authentication service layer**: `LoginForm` directly instantiates `AuthRepository`, mixing UI concerns with database access and leaving no place for lockout rules, session lifecycle, or audit logging.
- **Minimal validation**: `LoginForm` only checks `string.IsNullOrWhiteSpace`, and `AuthRepository` does not validate email format, length bounds, or control characters.
- **No brute force protection or session lifecycle**: There is no attempt counter, no lockout window, no persisted session token, no inactivity auto logout, and no audit trail for login or logout events.
- **Weaker legacy cryptography**: `AuthRepository` uses 100,000 PBKDF2 iterations and retains an unsalted SHA 256 hex fallback.
- **Unneeded `username` column**: Spec `0001` added `username` alongside `employee_email`, but the team wants email address only login to simplify credentials and validation.

Payroll data contains sensitive employee personally identifiable information and salary records. Security controls (fail closed login, brute force lockout, session expiration on idle, transport encryption, and immutable audit logs) are essential before shipping.

## Options considered

### Option 1: Fix in place inside `LoginForm` and `AuthRepository`

Patch `LoginForm.HandleSignIn` to remove the offline bypass, add email format checks directly in the form, and expand the single `AuthRepository` class to handle lockout, sessions, reset tokens, and audit logs.

**Pros**:
- Fastest initial change with minimal new files.
- Keeps existing call sites mostly unchanged.

**Cons**:
- Turns `AuthRepository` into a god class mixing employee queries, session persistence, reset tokens, cryptography, and business policy.
- Hard to unit test authentication rules (lockout timing, inactivity expiry, fail closed behavior) without hitting a real database.
- Couples UI validation tightly to `LoginForm` with no independent backend guard.

### Option 2: Layered `AuthenticationService` with focused repositories and separate frontend and backend validators

Introduce `IAuthenticationService` (`AuthenticationService`) as the orchestration layer, backed by four focused repositories (`IAuthRepository`, `ISessionRepository`, `IPasswordResetTokenRepository`, `IAuditLogRepository`), two separate validator classes (`LoginFormValidator` in the UI layer and `AuthInputValidator` in the service layer), upgraded PBKDF2 SHA 256 (600,000 iterations), hashed 32 byte session and reset tokens, and a WinForms inactivity monitor in `MainForm`.

**Pros**:
- Clean separation of UI, validation, business security rules, and EF Core persistence.
- Fully unit testable via repository interfaces and injected `TimeProvider` without needing a live PostgreSQL instance.
- **Zero runtime NuGet packages added**: uses standard .NET 9 cryptography and EF Core patterns the team already knows (adding only `Microsoft.EntityFrameworkCore.Sqlite` to the test project so repository queries and unique indexes run without a live PostgreSQL server).
- Sets up `password_reset_tokens` and `IPasswordResetTokenRepository` cleanly for future password reset work without bloating this release with SMTP configuration.

**Cons**:
- More classes and interfaces to wire up than a single repository patch.
- Maintaining separate frontend (`LoginFormValidator`) and backend (`AuthInputValidator`) validators introduces minor rule duplication that must be kept aligned via tests.

### Option 3: Adopt an external Identity Provider (OIDC / hosted auth service)

Offload sign in, lockout, and session management to a hosted identity provider (such as Auth0, Microsoft Entra ID, or Keycloak) using OAuth2 / OIDC loopback authentication in WinForms.

**Pros**:
- Delegates password storage, MFA, and password reset to a battle tested identity platform.

**Cons**:
- Adds external internet or server infrastructure dependencies and recurring operational setup for a desktop payroll app that only needs PostgreSQL.
- Breaks the single source of truth established in spec `0001` (requiring user synchronization between the identity provider and `employees.status`).

## Rationale

Option 2 directly addresses every gap in Context without adding infrastructure or NuGet sprawl. Because this is a .NET 9 Windows Forms desktop application talking directly to PostgreSQL, Option 3 adds unnecessary operational complexity and splits employee status from login eligibility. Option 1 would quickly tangle lockout logic, session tracking, and audit logging inside `LoginForm` and a monolithic `AuthRepository`, making security behavior brittle and hard to test.

Key technical decisions inside Option 2:

- **Lockout columns on `employees` vs in memory**: Storing `failed_login_attempts` and `locked_until` on `employees` only performs a single row update when an existing account enters a wrong password (at most 5 writes before locking for 15 minutes), so database load is negligible while preventing attackers from resetting the counter by restarting the app or switching workstations.
- **Constant time timing mitigation (recommended internal detail)**: Running a dummy PBKDF2 verification when an email is unknown or ineligible prevents an attacker from measuring response time differences to discover valid Admin or Supervisor email addresses. The runner up (returning immediately on unknown email) is slightly faster on misses but leaks account existence via timing.
- **`TimeProvider` injection (recommended internal detail)**: Injecting .NET 9 `TimeProvider` into `AuthenticationService` makes 15 minute lockout expiry and 2 hour inactivity tests instant and deterministic instead of flaky wall clock tests. The runner up (`DateTimeOffset.UtcNow` directly) requires sleeps or reflection in tests.
- **Throttled 5 minute DB heartbeat with `IMessageFilter` (recommended internal detail)**: Listening to WinForms input events (`WM_MOUSEMOVE`, `WM_KEYDOWN`, mouse clicks) and writing `last_activity_at` to PostgreSQL at most once every 5 minutes keeps DB traffic near zero while accurately reflecting active sessions and tolerating brief network blips.
- **PBKDF2 SHA 256 at 600,000 iterations with transparent upgrade**: Matches current OWASP guidance using built in .NET cryptography with zero extra dependencies, smoothly upgrades any existing 100,000 iteration dev admin hashes on next login, and eliminates the insecure unsalted SHA 256 fallback.
