# Verify: Create user account · spec 0005 · updated 2026-12-23
_Steps derived from spec 0005 acceptance criteria and value sourcing table. `/check verify` runs these; `/test` locks the durable ones._

## UI / manual
- [ ] Open `SystemAdminControl` -> Create User Account -> confirm no password field exists in Create or Edit mode, a 72 hour email delivery notice is shown in Create mode, and creating an active `SUPERVISOR` without an active company is blocked -> AC-1
- [ ] Create an active Supervisor with an assigned company and special characters in `FullName` (e.g. `Jane <Test>`) -> confirm Brevo delivers an HTML email with `ToName = FullName`, HTML-encoded values, a 12-character temporary password, and UTC expiry formatted `yyyy-MM-dd HH:mm UTC` (+72h) -> AC-2, AC-3, AC-5
- [ ] Create an inactive account (`IsActive = false`) -> confirm no email is sent and `temp_password_expires_at` is `NULL` -> AC-3
- [ ] Sign in with the temporary password within 72 hours -> confirm `FirstLoginPasswordModal` opens, rejects weak or identical passwords, and updates the password via GoTrue `PUT /auth/v1/user`, invalidating the temporary password and opening an `auth_sessions` row -> AC-6, AC-7
- [ ] Attempt sign in with an expired temporary password (>72h) -> confirm sign in is blocked with `TempPasswordExpired` and no `auth_sessions` row is created -> AC-6
- [ ] In `SystemAdminControl`, confirm `Resend Credentials` appears only for rows with `Status == "ACTIVE"` and `MustChangePassword == true`, click it with `ConfirmModal` confirmation, and verify a new 72 hour temporary password is emailed -> AC-8
- [ ] Click `Forgot password?` on `LoginForm` -> enter an email in `ResetPasswordModal` -> confirm `SendPasswordRecoveryAsync` is invoked -> AC-7
- [ ] Open `SystemAdminControl` -> Create User Account -> submit with an intentionally failing condition (for example duplicate email or misconfigured email relay) -> confirm `UserAccountEditorModal` shows `Creating...` while in flight, blocks closing while submitting, stays open on failure, and displays the real error reason in the inline error banner (and clears the banner when inputs change); also confirm Edit mode shows `Saving...` and handles `NotFound` / `DialogResult.Abort` cleanly -> AC-9, AC-11
- [ ] Create a valid active Supervisor account -> confirm `UserCreatedSuccessModal` opens styled with `AppTheme` design tokens, displays Full Name, Employee Code, Email, Role (`Supervisor`), Status (`Active`), and the 72 hour email delivery notice with UTC expiry without showing any plaintext password, and the new row is present in PostgreSQL `employees` and `employee_companies` -> AC-5, AC-10, AC-12
- [ ] Create a valid inactive account -> confirm `UserCreatedSuccessModal` opens showing `Inactive` status (`SurfaceMuted` / `TextSecondary`) and confirming no email was sent yet -> AC-3, AC-10
- [ ] Verify `.env` has valid `SUPABASE_FUNCTION_URL`, `SUPABASE_PUBLISHABLE_KEY`, `SUPABASE_AUTH_ADMIN_FUNCTION_URL` (or `SUPABASE_URL`), and matching `EMAIL_RELAY_SECRET` / `AUTH_ADMIN_SECRET` for the deployed Edge Functions -> AC-3, AC-12

## Commands
- [ ] `dotnet ef database update --project src\MCT.PayrollAttendance\MCT.PayrollAttendance.csproj --configuration Release` -> applies `AddEmployeeTempPasswordLifecycle` and adds `must_change_password` and `temp_password_expires_at` to `employees` -> AC-3, AC-6, AC-7, AC-12
- [ ] `dotnet test tests\MCT.PayrollAttendance.Tests\MCT.PayrollAttendance.Tests.csproj --no-restore -p:OutDir=bin\TestOut\ -v minimal` -> all tests pass including `CreateUserAccountTests` (password generation, email failure compensating delete, `AUTH_ROLLBACK_FAILED` audit, 72h expiry, first login rotation, resend credentials, structured DB exception handling with Auth cleanup, and `SupabaseAuthClient` nested `detail` parsing) -> AC-2, AC-3, AC-4, AC-5, AC-6, AC-7, AC-8, AC-11, AC-12

## Acceptance-criteria coverage
- AC-1: UI step 1 · AC-2: UI step 2, Command 2 · AC-3: UI steps 2, 3, 10, 11, Commands 1, 2 · AC-4: Command 2 · AC-5: UI steps 2, 9, Command 2 · AC-6: UI steps 4, 5, Commands 1, 2 · AC-7: UI steps 4, 7, Commands 1, 2 · AC-8: UI step 6, Command 2 · AC-9: UI step 8 · AC-10: UI steps 9, 10 · AC-11: UI step 8, Command 2 · AC-12: UI steps 9, 11, Commands 1, 2
