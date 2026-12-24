# 0005. Create user account with generated password and Brevo email

**Date**: 2026-12-23
**Status**: In Progress
**Rationale**: [rationale.md](rationale.md)

## Summary

This decision updates user account creation so Admins never set or view a user password. Instead, the system generates a strong 12 character temporary password, stores it in Supabase Auth, marks the account as requiring a password change on first sign in with a 72 hour expiration, and sends the credentials to the user's email through the existing Supabase Edge Function relay to Brevo. If sending the email or saving to PostgreSQL fails, the system rolls back cleanly and shows a clear inline error inside the modal instead of failing silently. When account creation succeeds, the Admin sees a dedicated success modal built with the application's design tokens so the outcome is unmistakable.

## Requirements

**User stories**:
- As a System Admin, I want the system to generate a strong temporary initial password and email it to the new user via Brevo so I never choose, see, or manually share user passwords.
- As a new Admin or Supervisor, I want to receive my login email and temporary password securely and be required to set my own password on first sign in so my account stays private.
- As a System Admin, I want to resend fresh 72 hour temporary credentials to an active user who has not yet completed their first sign in so expired onboarding emails do not block account setup.
- As a System Admin, I want clear loading feedback, inline error reporting when creation fails, and a design token success modal when creation succeeds so I always know whether the new account was saved in the database.

**Acceptance criteria**:
- **AC-1**: `UserAccountEditorModal` removes password input fields in both Create mode and Edit mode, displays a notice in Create mode that a 72 hour temporary password will be sent to the user's email, and requires at least one active company to be selected when creating an active `SUPERVISOR` account.
- **AC-2**: `UserAccountService.CreateAsync` uses `ISecurePasswordGenerator.Generate()` (`RandomNumberGenerator`) to generate a 12 character password with uppercase (`A` to `Z` excluding `O`, `I`), lowercase (`a` to `z` excluding `l`), digits (`2` to `9`), and symbols (`!@#$%^&*-_=+?`), picking at least one character from each group and Fisher Yates shuffling all 12 positions.
- **AC-3**: When `IsActive` is true, `UserAccountService.CreateAsync` verifies `IEmailService.IsConfigured` before creating the account, requires at least one active company for a `SUPERVISOR` (`ValidationError` otherwise), sets `employees.must_change_password = true` and `employees.temp_password_expires_at = created_at + 72 hours`, commits the PostgreSQL insert, and sends an HTML welcome email (`IsHtml = true`, `ToName = FullName`, expiry formatted in UTC `yyyy-MM-dd HH:mm UTC`) via `IEmailService` (`SupabaseEmailService` and the Brevo Edge Function). When `IsActive` is false, it skips the `IEmailService.IsConfigured` check, sets `must_change_password = true` and `temp_password_expires_at = NULL`, and sends no email until an Admin activates the account and uses `Resend Credentials`.
- **AC-4**: If `IEmailService.SendAsync` fails during `CreateAsync`, `UserAccountService` deletes the newly created `employees` row in a fresh `DbContext` (`CancellationToken.None`) and deletes the Supabase Auth user via `ISupabaseAuthClient.DeleteUserAsync`, returning `ServiceErrorCode.Conflict`. If either cleanup step fails, it writes an `AUTH_ROLLBACK_FAILED` row to `audit_logs` (`module = "USER"`, `table_name = "employees"`) using a separate `DbContext` (`CancellationToken.None`).
- **AC-5**: Neither `UserAccountDto`, the WinForms UI, application logs, nor `audit_logs` ever store, display, or return the plaintext generated password.
- **AC-6**: `AuthenticationService.LoginAsync` checks `must_change_password` and `temp_password_expires_at` after valid password verification: if `must_change_password` is true and (`temp_password_expires_at == NULL` or `temp_password_expires_at <= now`), it returns `AuthFailureReason.TempPasswordExpired` without opening an `auth_sessions` row; if `must_change_password` is true and `temp_password_expires_at > now`, it returns `AuthFailureReason.MustChangePassword` with `SupabaseAccessToken` and `AuthenticatedUser` (without opening an `auth_sessions` row or updating `last_login_at`) so `LoginForm` opens `FirstLoginPasswordModal` (New Password + Confirm Password). User chosen passwords must be 8 to 128 characters, contain no control characters, include at least one letter, one digit, and one non alphanumeric special character, and differ from the temporary password by ordinal comparison.
- **AC-7**: `AuthenticationService.CompleteFirstLoginPasswordChangeAsync` calls `ISupabaseAuthClient.UpdateOwnPasswordAsync` (GoTrue `PUT /auth/v1/user` using the user's JWT) to replace the temporary password (invalidating the old password), sets `must_change_password = false`, `temp_password_expires_at = NULL`, `last_login_at = now`, and `updated_at = now`, writes a `FIRST_LOGIN_PASSWORD_CHANGED` audit row, and opens the user's `auth_sessions` session. Future resets use the in app Forgot Password flow wired in `LoginForm` via `ISupabaseAuthClient.SendPasswordRecoveryAsync`.
- **AC-8**: `UserAccountService.ResendTemporaryCredentialsAsync` (and a `Resend Credentials` menu item in `SystemAdminControl`, hidden unless `Status == "ACTIVE"` and `MustChangePassword == true`, with `ConfirmModal` confirmation) verifies `_emailService.IsConfigured`, locks the `employees` row `FOR UPDATE`, rejects rows with `AuthUserId == null`, generates a fresh 12 character temporary password, updates Supabase Auth, resets `temp_password_expires_at = now + 72 hours`, `failed_login_attempts = 0`, and `locked_until = NULL`, revokes active sessions, emails the new credentials via `IEmailService`, and writes a `USER_RESEND_CREDENTIALS` audit row.
- **AC-9**: `UserAccountEditorModal` runs account submission asynchronously inside the modal (matching `CompanyEditorModal` with `BaseModalForm.BuildUnifiedFooter`) using typed callbacks (`Func<CreateUserRequest, Task<ServiceResult<UserAccountDto>>>` in Create mode, `Func<UpdateUserRequest, Task<ServiceResult<UserAccountDto>>>` in Edit mode). While in flight, it disables form inputs, blocks `Cancel`, `Esc`, and `FormClosing`, guards against double clicks, and shows a busy label (`Creating...` in Create mode, `Saving...` in Edit mode). On `ValidationError`, `Conflict`, `NotFound`, unknown error codes, or raw exceptions thrown by `onSubmitAsync`, it stays open and displays a styled inline error banner (`AppTheme.Colors.ErrorText` on `AppTheme.Colors.StatusLateBg`, falling back to `"Unable to save user account. Please try again."` if `Message` is blank, and clearing when any input changes). On `SessionInvalidated`, `Forbidden`, or `CompanyRevoked`, it sets `LastResult` and closes with `DialogResult.Abort` so `SystemAdminControl` handles redirection. On success, it sets `LastResult` and `SavedUser` and closes with `DialogResult.OK`.
- **AC-10**: When `UserAccountEditorModal` completes user creation with `DialogResult.OK` and `SavedUser` populated (Create mode only; Edit mode refreshes the grid without opening a success modal), `SystemAdminControl.CreateUserAsync` displays `UserCreatedSuccessModal` (inheriting `BaseModalForm` and styled exclusively with `AppTheme` design tokens: `SurfaceModal`, `SurfaceWhite`, `BorderModal`, `Radii.Modal`, `Radii.InputLarge`, `Primary`, `StatusActiveBg`, `StatusActiveFg` for `Active`, `SurfaceMuted` and `TextSecondary` for `Inactive`, `TextPrimary`, `TextSecondary`, `AppTheme.Typography`, and `AppButton` `PrimaryStandard` `Done` CTA). The modal displays human readable labels for the new user's Full Name, Employee Code (`UserAccountDto.EmployeeCode`), Email, Role (`Admin` or `Supervisor`), Status (`Active` or `Inactive`), and a delivery summary card (for `ACTIVE` accounts, confirming a 72 hour temporary password email was sent and showing `TempPasswordExpiresAt` in UTC `yyyy-MM-dd HH:mm UTC`; for `INACTIVE` accounts, confirming the account was saved as inactive and no email was sent yet) without ever displaying a plaintext password.
- **AC-11**: `UserAccountService.CreateAsync` catches `DbUpdateException`, `NpgsqlException`, and `TimeoutException` during the PostgreSQL write phase, attempts best effort Supabase Auth cleanup (`DeleteUserAsync`), logs the exception via `Trace.TraceError` (never logging passwords or raw SQL to the UI), attempts a best effort `AUTH_ROLLBACK_FAILED` audit write if Auth cleanup fails, and returns a structured `ServiceResult<UserAccountDto>.Fail(ServiceErrorCode.Conflict, ...)` with a user safe message (distinguishing PostgreSQL `23505` duplicate email vs duplicate employee code, and giving a safe non SQL message for schema `42703` / `42P01`, foreign key `23503`, connection, or timeout errors) instead of throwing unhandled exceptions. `SupabaseAuthClient.ExtractErrorMessage` checks nested `detail` (`msg`, `message`, `error_description`, or string `detail`) before top level `error_description`, `msg`, `error`, or `message`, falls back to HTTP status, and truncates to 300 characters so Admins see the real cause of Supabase Auth failures.
- **AC-12**: `SystemAdminControl.CreateUserAsync` and `EditUserAsync` wrap post modal `RefreshAllAsync()` calls in their own `try/catch` (after showing `UserCreatedSuccessModal` on Create so a grid refresh error never misleads the Admin into retrying creation), and rollout verification in `verify.md` confirms PostgreSQL migration state (`AddEmployeeTempPasswordLifecycle`) and Edge Function environment variables (`SUPABASE_FUNCTION_URL`, `SUPABASE_PUBLISHABLE_KEY`, `EMAIL_RELAY_SECRET`) so active and inactive user creation persists cleanly to `employees` and `employee_companies`.

## Decision

**Chosen option**: Option 1: Fix in place using SupabaseEmailService (Edge Function to Brevo) and employee lifecycle columns

Update `UserAccountService`, `UserAccountEditorModal`, `UserCreatedSuccessModal`, `SupabaseAuthClient`, `SystemAdminControl`, `AuthenticationService`, and `LoginForm` in place, storing `must_change_password` and `temp_password_expires_at` on `employees`, sending system generated 12 character credentials through `SupabaseEmailService` to the Brevo Edge Function, and surfacing clear inline error and design token success feedback during creation.

**Implementation skills**: `mct-design-engineer` (local workspace, `.agents/skills/mct-design-engineer/`)

## Feature design

**Data model sketch**:
Add two columns to `employees`:
- `must_change_password`: `BOOLEAN NOT NULL DEFAULT FALSE`
- `temp_password_expires_at`: `TIMESTAMPTZ NULL`

Update `UserAccountDto` to include `bool MustChangePassword` and `DateTimeOffset? TempPasswordExpiresAt` so `SystemAdminControl` can enable `Resend Credentials` only for active users who have not yet changed their initial password.

**State transitions**:
1. Account created (`ACTIVE`): `must_change_password = true`, `temp_password_expires_at = created_at + 72h`.
2. Resend credentials (`ACTIVE` and `must_change_password == true`): new password generated, `temp_password_expires_at = now + 72h`.
3. First login within 72h: user sets new password, `must_change_password = false`, `temp_password_expires_at = NULL`, old temporary password is invalid.
4. Expired (`must_change_password == true` and `now >= temp_password_expires_at`): sign in blocked until Admin resends credentials.

**API surface**:
| Surface | Operation | Key inputs | Key outputs | Auth | Key errors |
|---|---|---|---|---|---|
| `IUserAccountService.CreateAsync` | Create account + email credentials | `sessionToken`, `CreateUserRequest` (no `Password`) | `ServiceResult<UserAccountDto>` | `Permission.ManageUsers` | `ValidationError`, `Conflict`, `Forbidden`, `SessionInvalidated` |
| `UserAccountEditorModal` | Async create/edit dialog with busy state & inline error banner | `activeCompanies`, `existing?`, `onCreateAsync?` / `onUpdateAsync?` | `DialogResult` (`OK` / `Cancel` / `Abort`), `LastResult`, `SavedUser` | Admin UI | Inline banner on `ValidationError`, `Conflict`, `NotFound`, or thrown exception |
| `UserCreatedSuccessModal` | Design token confirmation dialog after creation | `UserAccountDto` (`SavedUser`) | `DialogResult.OK` (`Done`) | Admin UI | none |
| `IUserAccountService.ResendTemporaryCredentialsAsync` | Regenerate 72h temp password + email | `sessionToken`, `employeeId` | `ServiceResult<UserAccountDto>` | `Permission.ManageUsers` | `ValidationError`, `NotFound`, `Conflict` |
| `ISecurePasswordGenerator.Generate` | Generate 12 char password | none | `string` (12 chars) | internal | none |
| `ISupabaseAuthClient.UpdateOwnPasswordAsync` | Update user's own password | `userAccessToken`, `newPassword` | `ServiceResult<bool>` | user JWT | `ValidationError`, `Conflict` |
| `IAuthenticationService.LoginAsync` | Authenticate + check temp password state | `LoginRequest`, `machineName` | `AuthResult` (`MustChangePassword` / `TempPasswordExpired`) | public login | `InvalidCredentials`, `AccountLocked`, `TempPasswordExpired` |
| `IAuthenticationService.CompleteFirstLoginPasswordChangeAsync` | Replace temp password on first login | `email`, `userAccessToken`, `currentTempPassword`, `newPassword` | `AuthResult` (full session) | valid temp password + JWT | `ValidationError`, `TempPasswordExpired`, `InvalidCredentials` |

**Value sourcing**:
| Action | Value produced / displayed | Source |
|---|---|---|
| `CreateAsync` | Initial 12 character password | Generated in memory by `ISecurePasswordGenerator.Generate` (`RandomNumberGenerator`); never persisted in plaintext or returned |
| `CreateAsync` | `temp_password_expires_at` | `TimeProvider.GetUtcNow().AddHours(72)` |
| `CreateAsync` | Welcome email recipient, name, role | Normalized `request.Email`, trimmed `request.FullName`, normalized `request.Role` |
| `CreateAsync` | Email HTML encoding | `System.Net.WebUtility.HtmlEncode` applied to `FullName`, `Email`, `Role`, and generated password |
| `LoginAsync` | `MustChangePassword` and expiry check | `employees.must_change_password` and `employees.temp_password_expires_at` compared against `TimeProvider.GetUtcNow()` |
| `ResendTemporaryCredentialsAsync` | Target user email and name | Locked `employees` row (`FOR UPDATE`) in PostgreSQL |
| `UserCreatedSuccessModal` | Full Name, Employee Code, Email, Role, Status, delivery summary, UTC expiry | `UserAccountDto` returned by `UserAccountService.CreateAsync` (`EmployeeCode` auto generated as `ADM-NNN` or `SUP-NNN` when omitted; `Status` selects active emailed card with `TempPasswordExpiresAt` vs inactive saved card) |
| `UserAccountEditorModal` | Inline error message on failure | `ServiceResult.Message` (including nested `detail` extracted by `SupabaseAuthClient.ExtractErrorMessage` or structured PostgreSQL error message from `UserAccountService.CreateAsync`), falling back to `"Unable to save user account. Please try again."` when blank |

**Key invariants**:
- Generated passwords are always 12 characters with at least one uppercase letter, one lowercase letter, one digit, and one safe special character (`!@#$%^&*-_=+?`), excluding `0`, `O`, `1`, `l`, `I`.
- First login password changes must satisfy the same complexity rule (minimum 8 characters, at least one letter, one digit, and one special character) and must differ from the temporary password.
- Plaintext passwords are never stored in `employees`, `audit_logs`, `UserAccountDto`, or application logs.
- `ResendTemporaryCredentialsAsync` is rejected once `must_change_password` is `false` or when `Status != "ACTIVE"`.

**Security model**:
Only authenticated `ADMIN` users (`Permission.ManageUsers`) can create accounts or resend temporary credentials. `SupabaseEmailService` communicates with the Supabase Edge Function over HTTPS using `SUPABASE_PUBLISHABLE_KEY` (or `SUPABASE_ANON_KEY`) and `EMAIL_RELAY_SECRET` (`x-relay-secret`), keeping the Brevo API key strictly on the server. All HTML email values are encoded before rendering, and the email explicitly states the 72 hour expiration and mandatory change on first sign in.

**Configuration required**:
- `SUPABASE_FUNCTION_URL`: HTTPS URL of the Supabase Edge Function that relays email to Brevo.
- `SUPABASE_PUBLISHABLE_KEY`: Supabase project publishable key used to invoke the Edge Function.
- `EMAIL_RELAY_SECRET`: Optional shared secret header (`x-relay-secret`) verified by the Edge Function when configured; `EmailRelayOptions.Validate()` keeps its existing validation rules.

**Critical test scenarios**:
- Happy path: Admin creates an active Supervisor with an assigned company; a 12 character complex password is generated, `must_change_password` is `true`, `temp_password_expires_at` is 72 hours ahead, and `IEmailService.SendAsync` receives the credential email, verifies **AC-1**, **AC-2**, **AC-3**, **AC-5**.
- Failure case: `IEmailService.SendAsync` fails; `UserAccountService` performs a compensating delete of the `employees` row in a fresh `DbContext` and calls `ISupabaseAuthClient.DeleteUserAsync` to remove the Auth user, verifies **AC-4**.
- First login flow: User signs in within 72 hours, is forced to change password (meeting complexity and differing from temp password), `must_change_password` becomes `false`, `temp_password_expires_at` becomes `NULL`, and subsequent login with the old temp password fails, verifies **AC-6**, **AC-7**.
- Expired temp password and resend: User signs in after 72 hours and is blocked; Admin clicks `Resend Credentials` (hidden once `must_change_password == false`), issuing a new 72 hour password via Brevo, verifies **AC-8**.
- Modal async submit and failure handling: `UserAccountService.CreateAsync` hits a PostgreSQL `DbUpdateException` or `manage-auth-user` returns an error with a nested `detail` object; `CreateAsync` cleans up the Supabase Auth user and returns a structured `ServiceResult.Fail` with the diagnostic detail, and `UserAccountEditorModal` stays open displaying the inline error banner, verifies **AC-9**, **AC-11**, **AC-12**.
- Creation success modal: Admin creates an active or inactive account; after `CreateAsync` succeeds and commits to PostgreSQL, `UserCreatedSuccessModal` opens with `AppTheme` design tokens displaying the new account summary and email delivery state without exposing any password, verifies **AC-5**, **AC-10**.

## Build plan

No project build approach was recorded in `AGENTS.md` or `docs/scope/`, so this plan uses end to end Tracer Bullet slices for production safety.

1. Create an EF Core migration in `src/MCT.PayrollAttendance/Data/Migrations/` adding `must_change_password` (`BOOLEAN NOT NULL DEFAULT FALSE`) and `temp_password_expires_at` (`TIMESTAMPTZ NULL`) to `employees`, and update `EmployeeEntity` and `PayrollDbContext`, satisfies **AC-3**, **AC-6**, **AC-7**.
2. Implement `ISecurePasswordGenerator` / `SecurePasswordGenerator`, shared password complexity validation, and the HTML welcome credential email template (`IsHtml = true`, UTC expiry, `HtmlEncode`), satisfies **AC-2**, **AC-5**.
3. Wire `IEmailService` and `ISecurePasswordGenerator` into `UserAccountService` (via `AppServices.InitializeDefaults()`), update `CreateAsync` (remove `Password` from `CreateUserRequest`, commit DB then send email, delete row + `DeleteUserAsync` on failure, log `AUTH_ROLLBACK_FAILED` in fresh `DbContext`), and remove `NewPassword` from `UpdateUserRequest`, satisfies **AC-1**, **AC-3**, **AC-4**, **AC-5**.
4. Update `UserAccountEditorModal` to remove password inputs in Create and Edit modes, show the email delivery notice in Create mode, and require at least one active company for active Supervisors, satisfies **AC-1**.
5. Add `UpdateOwnPasswordAsync` (`PUT /auth/v1/user`) to `ISupabaseAuthClient`, update `AuthFailureReason` / `AuthenticationService` (`LoginAsync` and `CompleteFirstLoginPasswordChangeAsync`), add `FirstLoginPasswordModal`, and wire `LoginForm` Forgot Password to `SendPasswordRecoveryAsync`, satisfies **AC-6**, **AC-7**.
6. Implement `UserAccountService.ResendTemporaryCredentialsAsync` and add the `Resend Credentials` menu item (plus Pending Setup indicator) in `SystemAdminControl`, hidden unless `Status == "ACTIVE"` and `MustChangePassword == true`, satisfies **AC-8**.
7. Add unit tests covering password generation, email failure rollback, 72 hour expiry, first login rotation, and resend credentials authorization, satisfies **AC-2**, **AC-3**, **AC-4**, **AC-6**, **AC-7**, **AC-8**.
8. Harden `UserAccountService.CreateAsync` to catch `DbUpdateException` / `NpgsqlException` / `TimeoutException`, clean up the Supabase Auth user, log via `Trace.TraceError`, and return structured `ServiceResult.Fail` responses; update `SupabaseAuthClient.ExtractErrorMessage` to include nested `detail` messages from `manage-auth-user`, satisfies **AC-11**, **AC-12**.
9. Refactor `UserAccountEditorModal` to run `onSubmitAsync` inside the modal with `BaseModalForm.BuildUnifiedFooter`, busy state, and an inline error banner (matching `CompanyEditorModal`), and add `UserCreatedSuccessModal` styled with `AppTheme` design tokens; wire both in `SystemAdminControl.CreateUserAsync` and `EditUserAsync` with `try/catch` refresh guards, satisfies **AC-9**, **AC-10**, **AC-12**.
10. Verify PostgreSQL migration state (`AddEmployeeTempPasswordLifecycle`) and add unit tests covering DB exception handling + Auth cleanup, nested `detail` error parsing in `SupabaseAuthClient`, and `UserCreatedSuccessModal` display invariants (no plaintext password), satisfies **AC-5**, **AC-10**, **AC-11**, **AC-12**.

## Consequences

**Positive**:
- Admins never see, choose, or handle user passwords in plaintext.
- Every newly created account starts with a high entropy 12 character password and must rotate it within 72 hours.
- Brevo API credentials remain isolated on the Supabase Edge Function server.

**Negative / tradeoffs**:
- Account creation now depends on the Supabase Edge Function email relay being reachable; temporary email outages block creating active accounts.
- Existing `UserAccountService` unit tests that pass `Password` in `CreateUserRequest` must be updated to the new signature.

**Neutral**:
- Users who miss the 72 hour window require an Admin to click `Resend Credentials` before their first sign in.

## Migration plan

**Strategy**: Fix in place with additive nullable/defaulted columns.
**Phases**:
1. Apply the PostgreSQL migration adding `must_change_password BOOLEAN NOT NULL DEFAULT FALSE` and `temp_password_expires_at TIMESTAMPTZ NULL` to `employees`. Existing accounts default to `must_change_password = false` and are unaffected.
2. Deploy the updated WinForms client (`MCT.PayrollAttendance`) with `UserAccountService`, `UserAccountEditorModal`, `AuthenticationService`, and `LoginForm` changes.
**Rollback**: Revert the WinForms client release; the two additive columns on `employees` are safe to leave in place or drop later.
**Risks**: If `SUPABASE_FUNCTION_URL` or `SUPABASE_PUBLISHABLE_KEY` is missing in `.env` on a workstation, `CreateAsync` fails fast with a clear configuration error before creating any account (and if `EMAIL_RELAY_SECRET` is configured on the Edge Function, a missing or mismatched client value returns HTTP 401 and triggers compensating cleanup).
