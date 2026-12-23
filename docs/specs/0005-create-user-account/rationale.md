# Rationale: 0005. Create user account with generated password and Brevo email

## Context

In the original `UserAccountEditorModal` and `UserAccountService`, an Admin typed a password when creating an Admin or Supervisor account, and could also type a replacement password when editing an account. That meant the Admin knew the user's password, the password was not guaranteed to contain letters, numbers, and special characters, and the user received no automated email with their credentials.

The application already runs on C# .NET 9 Windows Forms, PostgreSQL via Entity Framework Core (EF Core), Supabase Auth (`ISupabaseAuthClient`), and a Supabase Edge Function email relay (`SupabaseEmailService`) that sends email through Brevo while keeping the Brevo API key on the server. Leaving password entry in the Admin modal created an avoidable security gap and forced manual credential sharing outside the application.

During live Admin testing of the first implementation pass, a second gap surfaced: creating a user showed neither a success modal nor a clear failure indication, and no new row appeared in PostgreSQL. Code inspection revealed four compounding causes:
1. `UserAccountEditorModal` closed immediately when the Admin clicked `Create Account`, before `UserAccountService.CreateAsync` even ran, leaving no busy indicator and no inline error banner.
2. `SystemAdminControl.CreateUserAsync` awaited `CreateAsync` with no `try/catch` and showed no confirmation modal on success; on failure it relied on `AppServices.HandleAuthorizationFailure`, which either showed a generic `Notice` Windows `MessageBox` or nothing at all if the owner form was unavailable or the message was empty.
3. `UserAccountService.CreateAsync` rethrew `DbUpdateException` / `NpgsqlException` unhandled into the `async void` button handler instead of returning a structured `ServiceResult.Fail` (for example if the `AddEmployeeTempPasswordLifecycle` migration was not yet applied to PostgreSQL or a constraint failed), and rolled back the row silently when email relay failed.
4. `SupabaseAuthClient.ExtractErrorMessage` only read the top level `error` field from `manage-auth-user` (`Failed to create Supabase Auth user.`) and dropped the nested `detail` object containing the real GoTrue reason.

## Update rationale (modal feedback and error handling)

Moving async submission inside `UserAccountEditorModal` matches the already proven `CompanyEditorModal` pattern from spec 0004: the Admin sees a busy state while Supabase Auth, PostgreSQL, and Brevo run, and any validation, Auth, database, or email relay error appears immediately in an inline error banner without losing the form inputs. Adding a dedicated `UserCreatedSuccessModal` built on `BaseModalForm` and `AppTheme` design tokens (mirroring `PasswordUpdatedModal`) replaces silent completion with an unmistakable confirmation of the created account and its email delivery state. Converting database exceptions in `CreateAsync` into structured `ServiceResult.Fail` responses (with Auth cleanup preserved) and surfacing `detail` from `manage-auth-user` ensures failures are always diagnosed and visible instead of disappearing silently.

## Options considered

### Option 1: Fix in place using SupabaseEmailService (Edge Function to Brevo) and employee lifecycle columns

Keep `UserAccountService`, `AuthenticationService`, `UserAccountEditorModal`, and `SupabaseEmailService` in place, update the `employees` table with `must_change_password` and `temp_password_expires_at`, add a cryptographic password generator, and enforce first login password rotation in `LoginForm`.

**Pros**:
- Reuses the existing `SupabaseEmailService` and Supabase Edge Function so the Brevo API key never ships in the desktop application.
- Keeps the change localized to existing user management and login layers with minimal new infrastructure.

**Cons**:
- Requires a small PostgreSQL schema migration (`must_change_password` and `temp_password_expires_at` on `employees`) and an update to `LoginForm` for the forced password change step.

### Option 2: Call the Brevo REST API directly from the desktop client

Add a direct HTTP client in `MCT.PayrollAttendance` that posts to the Brevo API using a Brevo API key stored in `.env` or `appsettings.json`.

**Pros**:
- Avoids depending on the Supabase Edge Function relay for sending emails.

**Cons**:
- Exposes the Brevo API key on every client workstation running the Windows Forms app, creating a credential leak risk.

### Option 3: Store temporary password state only in Supabase Auth user metadata

Store `must_change_password` and `temp_password_expires_at` inside Supabase Auth `user_metadata` instead of adding columns to `employees`.

**Pros**:
- Avoids altering the PostgreSQL `employees` table.

**Cons**:
- Forces extra Supabase Auth admin lookups during login and user listing, and scatters user account state across two stores.

## Rationale

Reusing `SupabaseEmailService` satisfies the requirement to send credentials via Brevo while keeping the Brevo API key strictly on the server behind HTTPS and `x-relay-secret`. Storing `must_change_password` and `temp_password_expires_at` directly on `employees` lets `AuthenticationService.LoginAsync` enforce the 72 hour window and first login rotation in the same PostgreSQL query it already executes, with zero extra network round trips. Performing a compensating delete of both the `employees` row and the Supabase Auth user when email delivery fails guarantees that Admins never leave behind accounts that have no delivered credentials (with the accepted tradeoff that an ambiguous timeout after Brevo accepts the email deletes the account even if the email arrives).
