# Verify: secure user login and authentication service (spec 0002, updated 2026-12-22)

_Steps derived from spec 0002 acceptance criteria and value sourcing table. `/check verify` runs these; `/test` locks the durable ones._

## UI / manual

- [ ] Launch the desktop app with PostgreSQL stopped or invalid `.env` credentials, submit a valid email and password, and expect the inline card error banner to appear, Sign In to remain blocked, and `MainForm` never to open -> AC-4, AC-7
- [ ] In `LoginForm`, submit blank email, `admin@localhost` (no domain dot), `"Admin" <admin@mct.com>` (display name syntax), an email over 100 chars, a 7 char password, and a password with a control character, and expect inline field errors with no database call -> AC-4
- [ ] Submit a valid admin email with mixed casing and leading/trailing spaces plus the right password while PostgreSQL is running, and expect Sign In to disable briefly, `MainForm` to open, `auth_sessions` to hold a 64 char SHA 256 `token_hash` (with `machine_name` and `expires_at = now + 2 hours`), and `audit_logs` to record `LOGIN_SUCCESS` with `module = 'AUTH'` and `table_name = 'employees'` -> AC-5, AC-8
- [ ] Enter the wrong password 4 times for an active admin email and expect `"Invalid email address or password."` each time; enter it a 5th time and expect an inline card error banner showing remaining lockout minutes (15 minutes) and one `LOGIN_LOCKED` row in `audit_logs`; close and reopen the app and try the correct password during the 15 minute window, expecting the lockout to persist without adding duplicate `LOGIN_LOCKED` rows -> AC-6
- [ ] Click `Forgot password?` on `LoginForm` and expect the System Administrator notice dialog instead of the stub reset modals -> AC-7
- [ ] While signed in to `MainForm`, stay active for more than 5 minutes and confirm `auth_sessions.last_activity_at` and `expires_at` refresh at most once every 5 minutes; then leave the workstation idle (or sleep the PC) for 2 hours and confirm any open modal closes, `auth_sessions.revoked_at` is set, `SESSION_EXPIRED` is audited, `AppSession` clears, and the app returns to `LoginForm` -> AC-9
- [ ] Sign in again and click Log Out (and in another run close `MainForm` via `X` or Alt+F4), confirming `auth_sessions.revoked_at` is set, `LOGOUT` is audited once, and `AppSession` is cleared -> AC-8, AC-9

## Commands

- [ ] Apply `docs/migrations/v4_to_v5_secure_auth_sessions.sql` to your PostgreSQL database (`psql -v ON_ERROR_STOP=1 -f docs/migrations/v4_to_v5_secure_auth_sessions.sql`) and inspect `\d employees`, `\d auth_sessions`, `\d password_reset_tokens` to confirm `username` and `ux_employees_username` are dropped, `failed_login_attempts` and `locked_until` exist, `ck_employees_role_credentials` requires email and password for `ADMIN`/`SUPERVISOR`, and both new tables have `ON DELETE CASCADE` to `employees(employee_id)` -> AC-1, AC-2
- [x] Run `$env:DOTNET_ROLL_FORWARD = 'Major'; dotnet test tests\MCT.PayrollAttendance.Tests\MCT.PayrollAttendance.Tests.csproj --no-restore -nr:false -m:1 --nologo` and expect all 56 tests to pass (22 entity `PayrollDbContext` model, independent `LoginFormValidator` and `AuthInputValidator`, PBKDF2 600k hashing and 100k transparent upgrade, 5 attempt / 15 minute lockout, anti enumeration, fail closed on DB/audit error, 2 hour inactivity and wake from sleep expiration, `PasswordResetTokenRepository` lifecycle, `DbContextFactory` `SslMode=Prefer` / `DB_SSL_MODE` validation, and `DatabaseSeeder.SeedAdminAsync`) -> AC-1, AC-2, AC-3, AC-4, AC-5, AC-6, AC-7, AC-8, AC-9, AC-10

## Acceptance criteria coverage

- AC-1: SQL migration check + `DbContextModelTests`
- AC-2: SQL migration check + `DbContextModelTests` + `PasswordResetTokenRepository` test
- AC-3: `AuthenticationServiceTests` exercising all four repositories
- AC-4: `LoginForm` manual validation check + `AuthValidatorsAndCryptoTests`
- AC-5: `LoginForm` happy path + `AuthValidatorsAndCryptoTests` + `AuthenticationServiceTests`
- AC-6: Lockout manual check + `AuthenticationServiceTests`
- AC-7: Offline `LoginForm` manual check + `Forgot password?` check + `AuthenticationServiceTests`
- AC-8: Session + audit manual checks + `AuthenticationServiceTests`
- AC-9: Inactivity, wake from sleep, logout, and window close manual checks + `AuthenticationServiceTests`
- AC-10: `dotnet test` command + `DbContextModelTests` + `AuthenticationServiceTests`
