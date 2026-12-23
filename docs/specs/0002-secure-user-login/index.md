# 0002. Secure user login and authentication service

**Date**: 2026-12-22
**Status**: In Progress

## Summary

This decision introduces a dedicated `AuthenticationService` with focused data repositories, separate frontend and backend input validators, persisted session tokens with 2 hour inactivity auto logout, password reset token storage ready for future use, 5 attempt / 15 minute account lockout, and stronger password and transport cryptography. It also simplifies login to email address only by dropping the `username` column from `employees`, and closes the fail open bug in `LoginForm` where database errors previously allowed unauthenticated entry. For building, this adds two database tables (`auth_sessions` and `password_reset_tokens`), updates `employees` and `PayrollDbContext` (22 mapped entities total), separates UI validation from service validation, and wires session tracking into `MainForm` and `AppSession`.

See [rationale.md](rationale.md) for context, options considered, and decision rationale.

## Requirements

**User stories**:
- As an Admin or Supervisor, I want to sign in securely with my email address and password so unauthorized users cannot access payroll data even if the database is offline.
- As a security conscious administrator, I want repeated wrong passwords to lock an account for 15 minutes in PostgreSQL so restarting the desktop app cannot bypass brute force protection.
- As an Admin or Supervisor, I want my desktop session tracked with a hashed session token and automatically logged out after 2 hours of inactivity so unattended workstations do not expose payroll screens.
- As a developer, I want independent frontend and backend field validation plus focused authentication repositories so `LoginForm` gives fast inline feedback while `AuthenticationService` remains safe regardless of caller.

**Acceptance criteria**:
- **AC-1**: `employees` drops `username` and `ux_employees_username`, adds `failed_login_attempts` (`INTEGER`, `NOT NULL`, default `0`, `CHECK (failed_login_attempts >= 0)`) and `locked_until` (`TIMESTAMPTZ`, `NULL`), and updates `ck_employees_role_credentials` so `ADMIN` and `SUPERVISOR` require non blank `employee_email` and `password_hash`, while `EMPLOYEE` requires `password_hash IS NULL` (keeping `employee_email` optional for regular employees).
- **AC-2**: PostgreSQL schema and `PayrollDbContext` add `auth_sessions` (`session_id`, `employee_id`, `token_hash`, `machine_name`, `created_at`, `last_activity_at`, `expires_at`, `revoked_at`) and `password_reset_tokens` (`token_id`, `employee_id`, `token_hash`, `created_at`, `expires_at`, `used_at`, `revoked_at`), both with `ON DELETE CASCADE` to `employees(employee_id)` (configured after the default `Restrict` loop in `PayrollDbContext`) and unique indexes on `token_hash` (22 mapped EF Core entities total, zero shadow foreign keys).
- **AC-3**: Four focused repositories exist behind interfaces (`IAuthRepository`, `ISessionRepository`, `IPasswordResetTokenRepository`, `IAuditLogRepository`) with concrete EF Core implementations, separating employee credential and atomic lockout persistence, session lifecycle persistence, reset token persistence, and append only auth audit logging.
- **AC-4**: Frontend validation (`LoginFormValidator` used by `LoginForm`) and backend validation (`AuthInputValidator` used by `AuthenticationService`) exist as separate validator classes, each enforcing: email required, trimmed before length check, max 100 characters, strict email format regex requiring a domain dot (no display name syntax); password required, never trimmed, minimum 8 characters, maximum 128 characters, rejecting any character where `char.IsControl(c)` is true; `LoginForm` displays inline field errors, an inline card error banner for non field errors (`AccountLocked`, `DatabaseUnavailable`), and disables the Sign In button while an authentication request is running.
- **AC-5**: `AuthenticationService.LoginAsync` queries `IAuthRepository.FindByEmailAsync` scoped to `role IN ('ADMIN','SUPERVISOR')` by normalized (trimmed, lowercase) `employee_email` and verifies passwords using PBKDF2 HMAC SHA 256 at 600,000 iterations (enforcing iteration bounds `100,000` to `2,000,000`, 16 byte salt, 32 byte hash, catching `FormatException` safely, removing the legacy unsalted SHA 256 fallback, transparently upgrading existing 100,000 iteration PBKDF2 hashes on successful sign in, and running a precomputed static 600,000 iteration dummy PBKDF2 verification when an email is unknown or inactive to reduce timing leaks).
- **AC-6**: Failed password attempts on an existing eligible account atomically update `failed_login_attempts` via a conditional SQL `UPDATE ... RETURNING`; on the 5th failed attempt, `locked_until` is set to `now + 15 minutes`, one `LOGIN_LOCKED` audit row is written, and `LoginAsync` immediately returns `AccountLocked` with remaining wait minutes. Subsequent attempts while already locked return `AccountLocked` with remaining wait minutes without incrementing the counter or writing duplicate `LOGIN_LOCKED` rows. `RecordSuccessfulLoginAsync` guards `WHERE locked_until IS NULL OR locked_until <= @now`, resets `failed_login_attempts = 0`, and clears `locked_until` (a fresh failure after expiry starts a new count at `1`). Unknown emails, wrong passwords (attempts 1 to 4), and inactive or `EMPLOYEE` accounts all return `"Invalid email address or password."`.
- **AC-7**: `LoginForm` fails closed whenever PostgreSQL is unreachable or misconfigured (`NpgsqlException`, `TimeoutException`, `InvalidOperationException`, `ArgumentException`, without permanently caching startup configuration failures in `Lazy<T>`): it blocks sign in, displays a clear database connection error in the card error banner, never sets `DialogResult.OK`, and never enters `MainForm` without a verified `AuthenticatedUser` and active session token. Clicking `Forgot password?` displays an informational notice directing the user to contact a System Administrator (leaving the unreferenced stub reset modal files on disk for the follow up spec).
- **AC-8**: Successful login generates a 32 byte cryptographically random session token (`RandomNumberGenerator`), stores only its 64 character SHA 256 hex hash in `auth_sessions` with `expires_at = now + 2 hours` (allowing multiple concurrent sessions per employee), and writes `LOGIN_SUCCESS` (`table_name = "employees"`, `record_id = employeeId`, `company_id = employee.CompanyId`) to `audit_logs` (failing closed and revoking the session if the `LOGIN_SUCCESS` audit write fails). `LoginForm` stores the returned user and raw session token in memory in `AppSession`. Failed attempts (`LOGIN_FAILED`), lockouts (`LOGIN_LOCKED`), explicit logouts (`LOGOUT`), and inactivity expirations (`SESSION_EXPIRED`) are audited with `module = "AUTH"` without ever logging raw emails, passwords, or tokens; duplicate logout or expiration calls skip duplicate audit rows when already revoked.
- **AC-9**: `MainForm` tracks user mouse and keyboard activity via a WinForms `IMessageFilter` and a 30 second timer (with a reentrancy guard against overlapping async ticks, and cleanup via `Application.RemoveMessageFilter` in `FormClosed`): `PreFilterMessage` checks `now - lastInputUtc >= 2 hours` *before* updating `lastInputUtc` (preventing wake from sleep bypass) and ignores stationary mouse moves; while active, it throttles DB heartbeat updates (`RefreshSessionAsync`) to at most once every 5 minutes (tolerating transient DB errors by retrying next tick, while immediately forcing logout if the DB reports `Revoked` or `Expired`); after 2 hours of continuous inactivity, it closes any open child modal, revokes the session in PostgreSQL, clears `AppSession`, informs the user, and returns to `LoginForm`. Explicit logout and closing `MainForm` (`X` / Alt+F4) also revoke the active session in PostgreSQL and clear `AppSession`.
- **AC-10**: `DbContextFactory` defaults PostgreSQL connections to `SslMode=Prefer` only when no explicit `SslMode` is present, allows `DB_SSL_MODE` to override it, and fails closed (`InvalidOperationException`) on an unrecognized `DB_SSL_MODE` value; `DatabaseSeeder.SeedAdminAsync` drops `username` (`SeedAdminAsync(fullName, email, password, ...)`), normalizes email, enforces password length 8 to 128 chars, and upgrades existing 100k hashes to 600k; automated unit tests in `MCT.PayrollAttendance.Tests` (adding `Microsoft.EntityFrameworkCore.Sqlite` to the test project only, zero new packages in the main app) verify the 22 entity `PayrollDbContext` model, both validators independently, PBKDF2 600k hashing and 100k upgrade, 5 attempt / 15 minute lockout, 2 hour inactivity and wake from sleep expiration, `PasswordResetTokenRepository` lifecycle, and fail closed behavior without requiring a live PostgreSQL server.

## Decision

**Chosen option**: Option 2: Layered `AuthenticationService` with focused repositories and separate frontend and backend validators

Introduce `IAuthenticationService` (`AuthenticationService`) as the single application boundary for login, logout, session validation, and session refresh, backed by four interface driven repositories (`IAuthRepository`, `ISessionRepository`, `IPasswordResetTokenRepository`, `IAuditLogRepository`), independent `LoginFormValidator` and `AuthInputValidator` classes, upgraded PBKDF2 SHA 256 (600,000 iterations) plus SHA 256 hashed 32 byte tokens, and `MainForm` inactivity tracking.

## Feature design

**Data model sketch**:

Updated table `employees`:
- **Dropped**: `username` column, `ux_employees_username` index
- **Added**:
  - `failed_login_attempts` (`INTEGER`, `NOT NULL`, default `0`, `CHECK (failed_login_attempts >= 0)`)
  - `locked_until` (`TIMESTAMPTZ`, `NULL`)
- **Kept**: `employee_id` (`BIGINT` identity, `PK`), `company_id` (`FK` to `companies(company_id)`, `RESTRICT`), `employee_code` (`VARCHAR(50)`, `UNIQUE`), `employee_name` (`VARCHAR(100)`), `employee_email` (`VARCHAR(100)`, `NULL`), `department` (`VARCHAR(50)`, `NULL`), `status` (`VARCHAR(50)`, default `'ACTIVE'`), `role` (`VARCHAR(50)`, default `'EMPLOYEE'`), `password_hash` (`VARCHAR(255)`, `NULL`), `last_login_at` (`TIMESTAMPTZ`, `NULL`), `created_at`, `updated_at`
- **Updated constraint** `ck_employees_role_credentials`: `(role = 'EMPLOYEE' AND password_hash IS NULL) OR (role IN ('ADMIN','SUPERVISOR') AND employee_email IS NOT NULL AND btrim(employee_email) <> '' AND password_hash IS NOT NULL AND btrim(password_hash) <> '')`
- **Kept unique index**: `ux_employees_email` on `LOWER(employee_email) WHERE employee_email IS NOT NULL AND role IN ('ADMIN','SUPERVISOR')`

New table `auth_sessions` (`1:N` from `employees`):
- `session_id` (`BIGINT` identity, `PK`)
- `employee_id` (`BIGINT`, `NOT NULL`, `FK` to `employees(employee_id)`, `ON DELETE CASCADE`)
- `token_hash` (`VARCHAR(64)`, `NOT NULL`, unique index `ux_auth_sessions_token_hash`)
- `machine_name` (`VARCHAR(100)`, `NULL`)
- `created_at` (`TIMESTAMPTZ`, `NOT NULL`, default `now()`)
- `last_activity_at` (`TIMESTAMPTZ`, `NOT NULL`, default `now()`)
- `expires_at` (`TIMESTAMPTZ`, `NOT NULL`)
- `revoked_at` (`TIMESTAMPTZ`, `NULL`)
- Index: `ix_auth_sessions_employee_active (employee_id, revoked_at, expires_at)`

New table `password_reset_tokens` (`1:N` from `employees`, ready for future password reset):
- `token_id` (`BIGINT` identity, `PK`)
- `employee_id` (`BIGINT`, `NOT NULL`, `FK` to `employees(employee_id)`, `ON DELETE CASCADE`)
- `token_hash` (`VARCHAR(64)`, `NOT NULL`, unique index `ux_password_reset_tokens_token_hash`)
- `created_at` (`TIMESTAMPTZ`, `NOT NULL`, default `now()`)
- `expires_at` (`TIMESTAMPTZ`, `NOT NULL`)
- `used_at` (`TIMESTAMPTZ`, `NULL`)
- `revoked_at` (`TIMESTAMPTZ`, `NULL`, set when invalidated by a newer token)
- Index: `ix_password_reset_tokens_employee_expires (employee_id, expires_at)`

Existing tables used without schema change:
- `employee_companies` (loads `AssignedCompanyIds` on login)
- `audit_logs` (`module = 'AUTH'`): `LOGIN_SUCCESS`, `LOGIN_FAILED`, `LOGIN_LOCKED` use `table_name = 'employees'` (`record_id = employee_id`, `company_id = employee.company_id` or `NULL` for unknown email; never storing raw email or password in `new_values`); `LOGOUT` and `SESSION_EXPIRED` use `table_name = 'auth_sessions'` (`record_id = session_id`, `company_id = employee.company_id`)

**State transitions**:
- **Account lockout**: `Unlocked` (`failed_login_attempts` in `0..4`, `locked_until IS NULL` or `<= now`) -> on wrong password incrementing to `5` -> `Locked` (`locked_until = now + 15 min`) -> after `now >= locked_until` -> next login succeeds (`failed_login_attempts = 0`, `locked_until = NULL`) or fails (`failed_login_attempts = 1`, `locked_until = NULL`).
- **Session lifecycle**: `Active` (`revoked_at IS NULL` and `expires_at > now`) -> on user activity every 5 minutes -> `Active` (`last_activity_at = now`, `expires_at = now + 2 hours`) -> on user logout -> `Revoked` (`revoked_at = now`, `LOGOUT` audited) OR on 2 hours idle -> `Expired` (`revoked_at = now`, `SESSION_EXPIRED` audited, `AppSession.Clear()`).
- **Password reset token lifecycle** (repository contract): `Unused` (`used_at IS NULL` and `expires_at > now`) -> `Used` (`used_at = now`) or `Invalidated` (when a newer token is created for the same employee or token expires).

**Interface surface**:
| Component / Method | Key inputs | Key outputs | Auth / Scope | Key errors / failure states |
|---|---|---|---|---|
| `LoginFormValidator.Validate` (frontend) | `email: string?`, `password: string?` | `FormValidationResult` (`IsValid`, `EmailError`, `PasswordError`) | UI thread (`LoginForm`) | Field errors for empty, invalid email format, email > 100 chars, password < 8 or > 128 chars, control chars |
| `AuthInputValidator.ValidateLogin` (backend) | `LoginRequest(Email, Password)` | `AuthValidationResult` (`IsValid`, `Errors: IReadOnlyDictionary<string, string>`) | `AuthenticationService` | Structured validation failure (`AuthFailureReason.ValidationFailed`) before any DB query |
| `IAuthenticationService.LoginAsync` | `LoginRequest(Email, Password)`, `machineName: string?`, `CancellationToken` | `AuthResult` (`Succeeded`, `User?`, `SessionToken?`, `FailureReason`, `Message`, `FieldErrors`, `LockedUntil?`) | Public sign in | `ValidationFailed`, `InvalidCredentials`, `AccountLocked`, `DatabaseUnavailable` (fail closed) |
| `IAuthenticationService.ValidateSessionAsync` | `rawSessionToken: string`, `CancellationToken` | `SessionStatusResult` (`IsActive`, `ExpiresAt?`, `Reason: SessionStatusReason` (`Active`, `Expired`, `Revoked`, `NotFound`)) | Authenticated session | Read only check of session validity without extending `expires_at` |
| `IAuthenticationService.RefreshSessionAsync` | `rawSessionToken: string`, `CancellationToken` | `SessionStatusResult` (`IsActive`, `ExpiresAt?`, `Reason: SessionStatusReason`) | Authenticated session | Returns `Expired`, `Revoked`, or `NotFound` if token missing, revoked, or past `expires_at`; caller tolerates transient DB exception and forces logout on `Revoked`/`Expired` |
| `IAuthenticationService.LogoutAsync` | `rawSessionToken: string`, `isInactivityTimeout: bool`, `CancellationToken` | `Task` | Authenticated session | Idempotent; looks up session by hash, revokes in DB, writes `LOGOUT` or `SESSION_EXPIRED` only if revocation transitioned an active row, swallows audit errors; caller (`MainForm`) clears `AppSession` |
| `IAuthRepository` | `FindByEmailAsync(normalizedEmail)` (filtered to `ADMIN`/`SUPERVISOR`), `RecordFailedAttemptAsync(employeeId, now, maxAttempts, lockDuration)` (atomic SQL `UPDATE ... RETURNING`), `RecordSuccessfulLoginAsync(employeeId, now, upgradedPasswordHash?)` (guarded by `locked_until IS NULL OR locked_until <= now`) | `EmployeeEntity?`, updated lockout state (`FailedAttempts`, `LockedUntil`, `TransitionedToLocked`) | Internal data layer | `NpgsqlException`, `TimeoutException`, `InvalidOperationException`, `ArgumentException` bubble to `AuthenticationService` for fail closed handling |
| `ISessionRepository` | `CreateAsync(AuthSessionEntity)`, `GetActiveByTokenHashAsync(tokenHash, now)`, `RefreshActivityAsync(sessionId, lastActivityAt, expiresAt)`, `RevokeByTokenHashAsync(tokenHash, revokedAt)` | `AuthSessionEntity?`, `bool` | Internal data layer | Unique `token_hash` constraint; returns `null`/`false` when not found or already revoked |
| `IPasswordResetTokenRepository` | `CreateAsync(PasswordResetTokenEntity)`, `GetValidByTokenHashAsync(tokenHash, now)`, `MarkUsedAsync(tokenId, usedAt)`, `InvalidateActiveForEmployeeAsync(employeeId, now)` | `PasswordResetTokenEntity?`, `bool` | Internal data layer | Rejects expired or already used tokens |
| `IAuditLogRepository` | `WriteAsync(AuditLogEntity)` | `Task` | Internal data layer | Append only insert; never throws away primary login failure if audit write fails after a DB error |
| `PasswordHasher` & `TokenGenerator` (`Utils` / `Services`) | `HashPassword(password)`, `VerifyPassword(password, storedHash, out bool needsRehash)`, `GenerateToken()`, `ComputeSha256Hex(rawToken)` | PBKDF2 600k string, `bool`, 32 byte Base64Url token, 64 char hex hash | Internal crypto helper | Rejects blank, malformed, or non `pbkdf2$` hashes (no unsalted SHA 256 fallback) |

**Value sourcing**:
| Action | Value produced / displayed | Source |
|---|---|---|
| `LoginAsync` | `normalizedEmail` | `request.Email.Trim().ToLowerInvariant()` from `LoginForm` input |
| `LoginAsync` | `now` | Injected `TimeProvider.GetUtcNow()` (`TimeProvider.System` in production, fake in unit tests) |
| `LoginAsync` | `MaxFailedAttempts` (`5`), `LockoutDuration` (`15 min`), `InactivityTimeout` (`2 hours`), `HeartbeatInterval` (`5 min`) | `AuthSecurityOptions` constants |
| `LoginAsync` | `remainingLockMinutes` in lockout message | `Math.Max(1, (int)Math.Ceiling((employee.LockedUntil.Value - now).TotalMinutes))` |
| `LoginAsync` | `rawSessionToken` | `RandomNumberGenerator.GetBytes(32)` encoded as Base64Url, kept in `AppSession` memory only |
| `LoginAsync` | `auth_sessions.token_hash` | Lowercase SHA 256 hex digest of `rawSessionToken` (64 chars) |
| `LoginAsync` | `auth_sessions.machine_name` | `Environment.MachineName` (trimmed/truncated to 100 chars) |
| `LoginAsync` | `auth_sessions.expires_at` | `now + TimeSpan.FromHours(2)` |
| `LoginAsync` | `AuthenticatedUser` (`EmployeeId`, `FullName`, `Email`, `Role`, `IsAdmin`, `HomeCompanyId`, `AssignedCompanyIds`) | `employees` row + `employee_companies` join rows (`Username` removed; `Email` is non null `string`) |
| `LoginAsync` | Upgraded `employees.password_hash` | Rehashed with PBKDF2 SHA 256 at 600,000 iterations when existing hash verifies with `< 600,000` iterations |
| `RefreshSessionAsync` | Updated `last_activity_at` and `expires_at` | `now` and `now + TimeSpan.FromHours(2)` from `TimeProvider` |
| `MainForm` inactivity monitor | `lastInputUtc` | Updated by `IMessageFilter` on `WM_MOUSEMOVE`, `WM_KEYDOWN`, `WM_LBUTTONDOWN`, `WM_RBUTTONDOWN`, `WM_MOUSEWHEEL` |
| `DbContextFactory` | PostgreSQL `SslMode` | `DB_SSL_MODE` env var if set (invalid value throws `InvalidOperationException`), else explicit `SslMode` from `PAYROLL_DB_CONNECTION`/`appsettings.json`, else `SslMode.Prefer` |
| `Program.cs` | `IAuthenticationService` wiring | Lightweight static factory method in `Program.cs` instantiating repositories, `TimeProvider.System`, and `AuthenticationService`, passed to `LoginForm` and `MainForm` |

**Key invariants**:
- **Fail closed**: `LoginForm` never transitions to `MainForm` unless `AuthenticationService.LoginAsync` returns `Succeeded == true` with a non null `AuthenticatedUser` and `SessionToken`.
- **Two independent validation gates**: `LoginFormValidator` validates in `LoginForm` for user experience; `AuthInputValidator` validates independently inside `AuthenticationService` before any database call.
- **No raw secrets at rest or in logs**: passwords are stored only as salted PBKDF2 SHA 256 hashes (600,000 iterations, 16 byte salt, 32 byte key); session and reset tokens are stored only as SHA 256 hashes; `audit_logs` never stores passwords or tokens.
- **No account enumeration**: unknown email, wrong password (attempts 1 to 4), inactive status, and `EMPLOYEE` role all return `"Invalid email address or password."` and run PBKDF2 verification (real or dummy) so response timing stays comparable.
- **Persistent lockout**: `failed_login_attempts` and `locked_until` live on `employees`, so restarting the app cannot bypass a 15 minute lock.
- **No legacy unsalted SHA 256 fallback**: `PasswordHasher.VerifyPassword` accepts only `pbkdf2$<iterations>$<base64Salt>$<base64Hash>` with `CryptographicOperations.FixedTimeEquals`.
- **Multiple concurrent sessions**: creating a new `auth_sessions` row does not revoke other active sessions for the same employee; logout or inactivity revokes only the current session's `token_hash`.

**Security model**:
- Only `employees` with `status = 'ACTIVE'` and `role IN ('ADMIN', 'SUPERVISOR')` and non blank `employee_email` and `password_hash` can sign in.
- Payroll data contains employee PII and compensation figures; therefore audit logging of all sign in, failed login, lockout, logout, and session expiration events into immutable `audit_logs` is mandatory.
- PostgreSQL transport defaults to `SslMode=Prefer` and supports `DB_SSL_MODE=Require` (or `VerifyFull`) via `.env` for production deployments.
- `AppSession` holds `CurrentUser` and `SessionToken` strictly in process memory and clears both on logout, inactivity expiration, or form close.

**Configuration required**:
- `DB_SSL_MODE` (optional in `.env` and `.env.example`): PostgreSQL TLS mode (`Prefer` by default; set to `Require` in production).

**Critical test scenarios**:
- Happy path: `LoginFormValidator` and `AuthInputValidator` accept valid email and 8+ char password; `AuthenticationService.LoginAsync` verifies PBKDF2 hash, resets failed attempts, creates hashed `auth_sessions` row, logs `LOGIN_SUCCESS`, and returns `AuthenticatedUser` plus raw session token, verifies **AC-4**, **AC-5**, **AC-8**.
- Validation rejection: both `LoginFormValidator` and `AuthInputValidator` independently reject blank email, malformed email, email > 100 chars, blank password, password < 8 chars, password > 128 chars, and control characters without hitting repositories, verifies **AC-4**.
- Lockout progression and recovery: 4 wrong passwords return generic error and increment `failed_login_attempts`; 5th wrong password sets `locked_until = now + 15m`, logs `LOGIN_LOCKED`, and returns lockout message with remaining minutes; attempt during lock fails even with correct password; attempt after 15m with correct password succeeds and resets `failed_login_attempts = 0`, verifies **AC-6**.
- Anti enumeration and eligibility: unknown email, `role = 'EMPLOYEE'`, and `status != 'ACTIVE'` all return `"Invalid email address or password."` and never create a session, verifies **AC-5**, **AC-6**.
- Transparent hash upgrade and legacy rejection: a valid 100,000 iteration PBKDF2 hash logs in and triggers rehash to 600,000 iterations; an unsalted SHA 256 hex hash is rejected, verifies **AC-5**.
- Fail closed on DB failure: when `IAuthRepository` throws a connectivity exception, `LoginAsync` returns `DatabaseUnavailable` (never `Succeeded`), verifies **AC-7**.
- 2 hour inactivity and heartbeat: `RefreshSessionAsync` extends `expires_at` to `now + 2h` while active; after 2 hours idle, `LogoutAsync(token, isInactivityTimeout: true)` sets `revoked_at` and writes `SESSION_EXPIRED`, verifies **AC-8**, **AC-9**.
- Reset token repository lifecycle: create stores only SHA 256 hash, `GetValidByTokenHashAsync` returns token before expiry and `null` after expiry or `MarkUsedAsync`, verifies **AC-2**, **AC-3**, **AC-10**.
- EF Core model metadata: `PayrollDbContext` maps 22 entity types, drops `username` and `ux_employees_username`, updates `ck_employees_role_credentials`, maps `auth_sessions` and `password_reset_tokens` with `Cascade` FK to `employees` and zero shadow FKs, verifies **AC-1**, **AC-2**, **AC-10**.

## Build plan

No project build approach is recorded in `AGENTS.md` or `docs/scope/`, so this plan uses end to end vertical slices (database schema and entities first, then repositories and crypto, then validation and `AuthenticationService`, then WinForms `LoginForm` and `MainForm` integration, then full automated test verification).

1. Update `docs/payroll_schema_v4.sql` and add SQL migration script `docs/migrations/v4_to_v5_secure_auth_sessions.sql` to drop `employees.username` and `ux_employees_username`, add `failed_login_attempts` and `locked_until` on `employees`, update `ck_employees_role_credentials` to require `employee_email` and `password_hash` for `ADMIN`/`SUPERVISOR`, and create `auth_sessions` and `password_reset_tokens` with indexes and `CASCADE` foreign keys, satisfies **AC-1**, **AC-2**.
2. Update `EmployeeEntity` in `Data/Entities/CompanyEmployeeEntities.cs`, add `AuthSessionEntity` and `PasswordResetTokenEntity` in `Data/Entities/AuthEntities.cs`, and update `PayrollDbContext.cs` (22 entities, updated check constraint, removed `ux_employees_username`, new `DbSet`s, indexes, and explicit `.WithMany()` FK wiring), satisfies **AC-1**, **AC-2**.
3. Update `DbContextFactory.cs` and `.env.example` to default `SslMode=Prefer` with `DB_SSL_MODE` override, and update `DatabaseSeeder.SeedAdminAsync` and `AuthenticatedUser` to remove `username` and authenticate by `email` with the upgraded 600,000 iteration hasher, satisfies **AC-1**, **AC-5**, **AC-10**.
4. Implement crypto helpers (`PasswordHasher` at 600k PBKDF2 SHA 256 with 100k transparent rehash and no unsalted SHA 256 fallback, plus `TokenGenerator` with 32 byte `RandomNumberGenerator` and SHA 256 hex hashing) and the four repository interfaces and EF Core implementations (`IAuthRepository`/`AuthRepository`, `ISessionRepository`/`SessionRepository`, `IPasswordResetTokenRepository`/`PasswordResetTokenRepository`, `IAuditLogRepository`/`AuditLogRepository`), satisfies **AC-3**, **AC-5**, **AC-8**.
5. Implement independent backend validator (`AuthInputValidator`), `AuthSecurityOptions`, `AuthResult` models, and `IAuthenticationService`/`AuthenticationService` (validation, dummy PBKDF2 timing mitigation, 5 attempt / 15 minute lockout, session creation, throttled refresh, logout, and audit logging), satisfies **AC-4**, **AC-5**, **AC-6**, **AC-8**.
6. Implement independent frontend validator (`LoginFormValidator`) and update `LoginForm.cs` to validate inline on edit and submit, disable Sign In while authenticating, call `AuthenticationService.LoginAsync`, fail closed on DB errors (removing the offline demo bypass), store user and token in `AppSession`, and replace the `Forgot password?` stub modal trigger with the System Administrator contact notice, satisfies **AC-4**, **AC-7**, **AC-8**.
7. Update `AppSession.cs` (hold `SessionToken` alongside `CurrentUser`), add `InactivitySessionMonitor` (`IMessageFilter` + 30 second idle check + 5 minute throttled DB heartbeat + 2 hour auto logout), and wire it plus explicit logout session revocation into `MainForm.cs` and `Program.cs`, satisfies **AC-8**, **AC-9**.
8. Update `DbContextModelTests.cs` (22 entities, dropped `username`, updated `ck_employees_role_credentials`, new tables/indexes) and add unit test suites for `LoginFormValidator`, `AuthInputValidator`, `PasswordHasher`, `AuthenticationService` (happy path, lockout, timing/eligibility, fail closed, 100k upgrade, inactivity expiry), and `PasswordResetTokenRepository`, satisfies **AC-10**.

## Migration plan

**Strategy**: Recreate fresh development databases from updated `docs/payroll_schema_v4.sql`, plus an idempotent single transaction SQL script `docs/migrations/v4_to_v5_secure_auth_sessions.sql` for existing development databases.

**Phases**:
1. **Precheck and apply schema migration (single transaction)**:
   - Run a `DO $$ ... RAISE EXCEPTION ... END $$` precheck aborting the transaction if any `ADMIN` or `SUPERVISOR` row has a null/blank `employee_email` or case insensitive duplicate `employee_email`.
   - Drop `ck_employees_role_credentials` and `ux_employees_username`.
   - Drop column `employees.username`.
   - Add `failed_login_attempts INTEGER NOT NULL DEFAULT 0 CHECK (failed_login_attempts >= 0)` and `locked_until TIMESTAMPTZ NULL`.
   - Recreate `ck_employees_role_credentials` requiring non blank `employee_email` and `password_hash` for `ADMIN` and `SUPERVISOR`, and `password_hash IS NULL` for `EMPLOYEE`.
   - Create `auth_sessions` and `password_reset_tokens` (including `revoked_at`) with their foreign keys and indexes.
2. **Deploy updated application binary**: existing 100,000 iteration PBKDF2 admin passwords continue working and silently upgrade to 600,000 iterations on next login.

**Rollback**:
- Dropping `employees.username` is lossy; restoring previous usernames requires a pre migration `pg_dump` backup. Revert the application commit and restore the pre migration backup (or drop the two new tables and two new columns on `employees`).

**Risks**:
- Any existing `ADMIN` or `SUPERVISOR` row in a dev database that had `username` set without `employee_email` will fail the updated `ck_employees_role_credentials` constraint until an email is assigned.
- Any legacy test account hashed with raw unsalted SHA 256 will no longer log in and must be reseeded with PBKDF2.

## Consequences

**Positive**:
- Closes the critical fail open vulnerability in `LoginForm` so an unreachable database can never grant access.
- Separates UI concerns, validation, business security rules, and data persistence into clean, testable layers.
- Persisted lockout and hashed session tokens protect against brute force attacks and unattended workstation exposure without adding any external NuGet packages or infrastructure.
- `password_reset_tokens` entity and repository are ready when email delivery and Forgot Password UI are tackled in a future spec.

**Negative / tradeoffs**:
- Dropping `employees.username` is a breaking change against spec `0001-merge-users-into-employees` and requires updating `AuthenticatedUser`, `DatabaseSeeder`, and `DbContextModelTests`.
- Maintaining two separate validator classes (`LoginFormValidator` and `AuthInputValidator`) means any future change to email or password rules must be updated in both places.
- 600,000 PBKDF2 iterations adds roughly 150 to 300 ms of CPU time per login on typical Windows office PCs (acceptable for human sign in, and offloaded off the UI thread via `Task.Run`).

**Neutral**:
- `PayrollDbContext` mapped entity count increases from 20 to 22 (`auth_sessions` and `password_reset_tokens`).
- Active sessions generate at most one lightweight `UPDATE auth_sessions` heartbeat every 5 minutes per logged in workstation.

## Follow-up

- [ ] Update spec [0001-merge-users-into-employees](../0001-merge-users-into-employees/index.md) note or cross reference once `0002` is implemented so readers know `employees.username` was intentionally removed in `0002`.
- [ ] Design the Forgot Password / email OTP flow (SMTP or transactional email provider, OTP/reset link UI, password complexity rules for new passwords) in a future spec reusing `password_reset_tokens` and `IPasswordResetTokenRepository`.
- [ ] Run `/audit` to create root `AGENTS.md` documenting the C# WinForms, EF Core, and authentication layer conventions.
