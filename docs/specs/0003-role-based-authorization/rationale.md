# 0003. Role based authorization and multi company access control (Rationale)

## Context

With `0001-merge-users-into-employees` and `0002-secure-user-login` completed, the MCT Payroll desktop application authenticates Admins and Supervisors against PostgreSQL (`employees` and `auth_sessions`). However, the application still lacks PostgreSQL backed authorization. Several WinForms screens still consult the legacy local JSON `AdminStore` and department based `SessionContext`, which operate on department names rather than companies and do not enforce database level multi company scoping.

The business requires strict role separation and multi company boundaries:
- **System Admins** act strictly as system configuration managers: they manage companies, Admin and Supervisor accounts, Supervisor company assignments, and employee records across all companies (including reassigning active or inactive employees at any time), and they review read only audit logs. They must not upload attendance, run payroll, or download payslips.
- **Supervisors** can be assigned to more than one company. They manage regular `EMPLOYEE` records (create, edit, deactivate, or permanently delete), upload Excel attendance, manage deductions, process payroll, and download payslips strictly for their assigned companies, with no access to system configuration or other companies.
- **Regular Employees** (`role = 'EMPLOYEE'`) never log into the system and cannot have accounts created.
- **Deletion and lifecycle rules** require hard deleting a user to cascade their owned records (`ON DELETE CASCADE`), hard deleting a company to unlink its staff and automatically mark any employee or supervisor left without an active company as `INACTIVE` (blocking login and active sessions), while preserving `audit_logs` for every system and user change.

> ⚠️ Premise note: Hard deleting companies and users with `ON DELETE CASCADE` permanently removes payroll and attendance history from PostgreSQL. While `audit_logs` rows are preserved via `ON DELETE SET NULL`, the operational payroll rows themselves cannot be recovered once deleted. Every delete action in the UI must use a clear destructive confirmation modal stating what will be permanently erased, and deactivate (`INACTIVE`) remains available whenever history needs to be kept.

Without a unified authorization design, screens risk leaking cross company payroll data, allowing privilege escalation (such as a Supervisor modifying another Supervisor or uploading another company's attendance), or failing open when a Supervisor's company access is revoked mid session.

## Options considered

### Option 1: UI only visibility guards and ad hoc repository company filters

Hide disallowed sidebar items in `MainForm` based on `AppSession.CurrentUser.Role` and pass `AppSession.ActiveCompanyId` as a query parameter into individual repositories, relying on cached in memory session claims until logout or heartbeat.

**Pros**:
- Fastest to implement with the fewest new classes.
- Zero extra database reads per action.

**Cons**:
- Easy to forget a company filter or role check in a new modal, report, or import service, causing silent cross company data leaks.
- Cached in memory claims let a deactivated Supervisor or a Supervisor removed from a company keep mutating data until their next login or heartbeat.
- No centralized place to record `ACCESS_DENIED` audit events consistently.

### Option 2: Centralized `AuthorizationService` with live PostgreSQL verification and UI guards

Introduce a single `IAuthorizationService` (`AuthorizationService`) with explicit `Permission` definitions called at the entry of every backend service method. Each call verifies the active session token, actor status, role, and live `employee_companies` assignment against PostgreSQL before allowing reads or writes, logging `ACCESS_DENIED` to `audit_logs` on violation. `MainForm`, `AppSidebar`, and `AppHeader` mirror the same permission matrix for navigation visibility and provide a global Active Company Switcher for Supervisors.

**Pros**:
- Defense in depth: even if a UI control is wired incorrectly, backend services fail closed and log the denial.
- Immediate revocation: deactivating a user or removing/deleting a company takes effect on the very next action without waiting for session expiry.
- Straightforward to unit test exhaustively against SQLite in `MCT.PayrollAttendance.Tests` without needing a live PostgreSQL server.

**Cons**:
- Adds one lightweight indexed query per authorized service action.
- Requires routing all screen mutations through service classes instead of direct `PayrollDbContext` queries inside WinForms code behind.

### Option 3: PostgreSQL Row Level Security (RLS) policies per database connection

Enable PostgreSQL Row Level Security on every company scoped table and set session variables (`SET LOCAL app.current_employee_id = ...`) on every opened database connection so PostgreSQL filters rows automatically.

**Pros**:
- Database engine enforces tenant isolation even against raw SQL queries.

**Cons**:
- Significant operational and EF Core complexity (connection pooling reset hazards, custom `DbConnectionInterceptor` required on every query, complex policies for Admins who need cross company config access but zero payroll access).
- Cannot be tested with the project's existing SQLite unit test harness (`MCT.PayrollAttendance.Tests`), slowing development and verification.

## Rationale

Option 2 is the right fit for this WinForms desktop application and team. Because the app connects directly to PostgreSQL over a local or managed network for a small number of concurrent Admin and Supervisor workstations, one indexed authorization check per user action costs only a few milliseconds while delivering immediate session invalidation and company revocation.

Option 1 fails the security and audit requirements: ad hoc filters and cached claims leave a window where a revoked Supervisor can still run payroll or import attendance, and they split authorization logic across dozens of UI controls. Option 3 (PostgreSQL RLS) adds heavy connection interceptor and policy maintenance overhead that does not pay off for a single desktop client app and breaks compatibility with the existing SQLite unit test suite. Option 2 keeps all authorization rules in one testable, readable C# service while letting PostgreSQL enforce referential integrity, credential constraints (`ck_employees_role_credentials`), and cascade rules cleanly.
