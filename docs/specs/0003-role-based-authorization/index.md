# 0003. Role based authorization and multi company access control

**Date**: 2026-12-22
**Status**: In Progress

## Summary

This decision introduces centralized, PostgreSQL backed authorization (access control) and multi company scoping across the MCT Payroll desktop application, replacing the older local JSON `AdminStore` and department based `SessionContext`. It enforces strict separation of duties between System Admins (configuration only: companies, users, employees across all companies, and read only audit logs) and Supervisors (operations only: employee CRUD, Excel attendance upload, deductions, payroll processing, and payslip download strictly within their assigned companies), while blocking regular `EMPLOYEE` records from having login credentials or accounts. It also updates database foreign keys so deleting a user cascades their owned data, deleting a company unlinks its staff and marks anyone left with no active company as `INACTIVE`, and `audit_logs` stay intact forever.

See [rationale.md](rationale.md) for context, options considered, and decision rationale.

## Requirements

**User stories**:
- As a System Admin, I want to manage companies, Admin and Supervisor accounts, company assignments, and all employees (including reassigning active or inactive employees anytime) while viewing read only audit logs so system configuration stays centralized and auditable.
- As a Supervisor assigned to one or more companies, I want to switch my active company in the top header and manage only regular `EMPLOYEE` records, upload Excel attendance, run payroll, and download payslips for my assigned companies so I can operate payroll safely without touching other companies or system configuration.
- As a security conscious administrator, I want regular `EMPLOYEE` records to never have login accounts, inactive users or supervisors with zero active companies to be blocked immediately, and every change or denied access attempt recorded in `audit_logs`.

**Acceptance criteria**:
- **AC-1**: PostgreSQL schema migration (`docs/migrations/v5_to_v6_authorization_and_cascades.sql`), `docs/payroll_schema_v4.sql`, and `PayrollDbContext` (22 entities, zero shadow foreign keys) update `employees.company_id` to nullable (`BIGINT NULL`, `ON DELETE SET NULL`), update actor columns (`employee_deductions.created_by`, `attendance_files.uploaded_by`, `attendance.recorded_by`, `payrolls.created_by`, `payroll_adjustments.created_by`) to nullable (`BIGINT NULL`, `ON DELETE SET NULL`), explicitly alter and map `audit_logs.employee_id` and `audit_logs.company_id` FKs to `ON DELETE SET NULL`, and set `ON DELETE CASCADE` for employee owned data (`employee_companies`, `employee_salaries`, `employee_allowances`, `employee_deductions`, `deduction_schedules`, `attendance`, `payroll_details`, `payroll_items`, `payroll_adjustments`, `auth_sessions`, `password_reset_tokens`) and company operational data (`employee_companies`, `attendance_files`, `attendance_imports`, `attendance`, `payrolls`), with `payroll_items.adjustment_id` set to `ON DELETE CASCADE` and `payroll_items.schedule_id`, `payroll_adjustments.applied_payroll_id`, `attendance.import_id`, and `attendance_imports.matched_employee_id` set to `ON DELETE SET NULL`. The migration also relaxes `payrolls` `CHECK` constraints so `approved_at`/`distributed_at` remain required while `approved_by`/`distributed_by` may become `NULL` on actor deletion, and updates the payroll lock triggers (`trg_payrolls_guard`, `trg_payroll_details_guard`, `trg_payroll_items_guard`, `trg_deduction_schedules_guard`, `trg_payroll_adjustments_guard`) to allow cascade deletes only when the transaction sets `SET LOCAL app.allow_cascade_delete = 'on'`.
- **AC-2**: A centralized `IAuthorizationService` (`AuthorizationService`) enforces all permissions fail closed by verifying the active session and actor directly against PostgreSQL on every authorized service action (checking that `auth_sessions` row exists with `revoked_at IS NULL AND expires_at > nowUtc`, `employees.status == "ACTIVE"`, `employees.role`, and for Supervisors live membership in `employee_companies` joined with `companies.is_active == true`). It returns one of four outcomes: `Allowed`, `SessionInvalidated` (actor missing, session missing or revoked, `INACTIVE`, or `SUPERVISOR` with zero active assigned companies; revokes any remaining active session), `CompanyRevoked` (valid `SUPERVISOR` whose requested `ActiveCompanyId` is no longer active or assigned while other active companies remain, refreshing `AssignedCompanies` without logging an attack), or `Denied` (valid actor lacking the required permission or attempting unauthorized cross company access, writing an `ACCESS_DENIED` row to `audit_logs` with `module = "AUTHZ"`, `table_name = "authorization"`, and `record_id = targetRecordId` or `NULL`).
- **AC-3**: Role separation of duties is strictly enforced in both `AuthorizationService` and UI navigation (`AppSidebar` and `MainForm` using existing page keys):
  - `ADMIN` can access only `Admin` (System Admin: Companies, Users, Audit Logs) and `Employees` (all companies), landing on `Admin` by default, and is denied access to `Dashboard`, `Attendance`, `Deductions`, `Payroll`, and `Payslips`.
  - `SUPERVISOR` can access `Dashboard`, `Employees`, `Attendance`, `Deductions`, `Payroll`, and `Payslips` scoped strictly to their active assigned company, landing on `Dashboard` by default, and is denied access to `Admin`.
  - `EMPLOYEE` cannot log in, cannot have an account created, and `ck_employees_role_credentials` continues to enforce `password_hash IS NULL` for `role = 'EMPLOYEE'`.
- **AC-4**: `AuthenticationService.LoginAsync` and `AuthRepository.FindByEmailAsync` (including `.Include(e => e.EmployeeCompanies).ThenInclude(ec => ec.Company)`) enforce the no company rule at sign in: a `SUPERVISOR` with zero active assigned companies (`companies.is_active == true`) or any `INACTIVE` user is denied login with the generic `"Invalid email address or password."` message (consistent with spec `0002` AC-6), while `ADMIN` accounts stay eligible to log in even with zero rows in `employee_companies` or `company_id IS NULL`. `AuthenticatedUser.HomeCompanyId` becomes `long?` and `AuthenticatedUser` carries active `(CompanyId, CompanyName)` pairs ordered by `company_name`.
- **AC-5**: Admin Company CRUD (`ICompanyService`) allows Admins to create, update, deactivate (`is_active = false`), reactivate (`is_active = true`), and hard delete companies (setting `SET LOCAL app.allow_cascade_delete = 'on'` inside the delete transaction). When a company is hard deleted or deactivated, in the same database transaction any `ACTIVE` `EMPLOYEE` whose `company_id` becomes `NULL` (or points to an inactive company) is set to `status = 'INACTIVE'` (preserving `'RESIGNED'` and `'TERMINATED'` statuses), and any `ACTIVE` `SUPERVISOR` left with zero remaining active companies in `employee_companies` is set to `status = 'INACTIVE'` with all their active `auth_sessions` revoked immediately (for Supervisors who still have another active company, if their home `company_id` was the deleted company it updates to their first remaining active company); Admins remain `ACTIVE`. Reactivating a company keeps previously inactivated staff `INACTIVE` until an Admin explicitly reactivates or reassigns them. Every company mutation writes an `audit_logs` entry (`module = "COMPANY"`).
- **AC-6**: Admin User Management (`IUserAccountService`) allows Admins to create, update, deactivate, reactivate, and hard delete (`ON DELETE CASCADE` with `SET LOCAL app.allow_cascade_delete = 'on'`) `ADMIN` and `SUPERVISOR` accounts and manage each Supervisor's multi company assignments in `employee_companies`. Creating a user accepts an optional `employeeCode` (auto generating `ADM-NNN` or `SUP-NNN` when omitted), sets `company_id = NULL` for `ADMIN` and first active assigned company (or `NULL`) for `SUPERVISOR`, and creates a `SUPERVISOR` with zero active companies as `INACTIVE`. Safeguards lock active Admin rows (`SELECT employee_id FROM employees WHERE role = 'ADMIN' AND status = 'ACTIVE' FOR UPDATE` in PostgreSQL) inside the transaction to prevent concurrent races, blocking any Admin from deleting, deactivating, or demoting themselves or the last remaining `ACTIVE` Admin. Explicit deactivation, password reset, Admin to Supervisor demotion, or removing all active companies from a Supervisor revokes all active `auth_sessions`; assigning an active company to an `INACTIVE` Supervisor automatically sets them back to `ACTIVE` unless the Admin explicitly leaves Active unchecked. Every user and assignment mutation writes an `audit_logs` entry (`module = "USER"`, using `table_name = "employee_companies"` and `record_id = employeeId` for assignment changes, never logging `password_hash` or raw passwords).
- **AC-7**: Employee Management (`IEmployeeService` and updated `EmployeeRepository` handling nullable `CompanyId` and filtering `role == "EMPLOYEE"`) supports two scopes:
  - Admins can create (requiring an active target company, returning `422` if missing or inactive), update, deactivate, reactivate, hard delete (`ON DELETE CASCADE` with `SET LOCAL app.allow_cascade_delete = 'on'`), and reassign (`company_id`) any `ACTIVE` or `INACTIVE` regular `EMPLOYEE` across all companies at any time; reassigning an `INACTIVE` employee to an active company automatically sets `status = 'ACTIVE'` unless the Admin explicitly leaves Active unchecked.
  - Supervisors can create, update, deactivate, reactivate, and hard delete (`ON DELETE CASCADE`) only regular `EMPLOYEE` records (`role = 'EMPLOYEE'`, `password_hash = NULL`) inside their currently active assigned company, cannot change `role`, cannot set credentials, cannot assign or transfer employees to another company, and cannot view, edit, or delete `ADMIN` or `SUPERVISOR` records even if they share a company.
  - Every employee mutation writes an `audit_logs` entry (`module = "EMPLOYEE"`).
- **AC-8**: `AppSession` tracks `ActiveCompanyId` and `AssignedCompanies` (active `(CompanyId, CompanyName)` pairs ordered by `company_name`) for Supervisors, and `AppHeader` displays a global Active Company Switcher dropdown for Supervisors (hidden for Admins; per page `"All Companies"` filters on Supervisor screens are removed). Switching companies reloads the current screen scoped to the new `ActiveCompanyId`. If a live authorization check returns `SessionInvalidated` mid session, `MainForm` immediately clears `AppSession`, notifies the user, and returns to `LoginForm`; if it returns `CompanyRevoked`, `AppSession` refreshes `AssignedCompanies`, switches to the first remaining active company, reloads the screen, and notifies the Supervisor.
- **AC-9**: Supervisor operational workflows enforce live Supervisor authorization for `ActiveCompanyId` on every read and write and log key mutations to `audit_logs`: Attendance import (`IAttendanceImportService`, supporting `.xlsx` via `ClosedXML` alongside `.csv`) scopes matching strictly to `ActiveCompanyId` and `role = 'EMPLOYEE'` + `status = 'ACTIVE'`, importing valid rows and recording rows belonging to other companies, inactive employees, or unknown codes with status `'ERROR'` (matching `payroll_schema_v4.sql` `CHECK` constraint) and an explicit error reason; Dashboard, Deductions, Payroll Processing, and Payslip download screens gate access through `IAuthorizationService`, filter all displayed and calculated employee data strictly to `ActiveCompanyId`, and write `audit_logs` entries (`IMPORT`, `GENERATE_PAYROLL`, `DOWNLOAD_PAYSLIP`), while full database `payrolls`/`payroll_periods` persistence stays in its dedicated follow up spec.
- **AC-10**: Legacy JSON and department state (`Services/AdminStore.cs`, `Services/SessionContext.cs`, unscoped `Services/AttendanceStore.cs` / `attendance.json`, `Models/AdminModels.cs`, and legacy `AdminAccessTests.cs`) are retired and replaced so PostgreSQL backed `AppSession` and `IAuthorizationService` are the single source of truth; Admins can view (read only, paginated, filterable by module, canonical action, company, date) `audit_logs` in `SystemAdminControl`; and automated unit tests in `MCT.PayrollAttendance.Tests` verify the updated 22 entity `PayrollDbContext` cascade/set null metadata, `AuthorizationService` permission matrix, `CompanyRevoked` and `SessionInvalidated` flows, company deletion/inactivation cascade rules (preserving `RESIGNED`/`TERMINATED` statuses), Admin self/last admin safeguards, Supervisor privilege escalation prevention, and mixed company Excel/CSV attendance import isolation without requiring a live PostgreSQL server.

## Decision

**Chosen option**: Option 2: Centralized `AuthorizationService` with live PostgreSQL verification and UI guards

All role and multi company access control is enforced by a single PostgreSQL backed `AuthorizationService` called on every backend service operation (with live session, active status, and company assignment verification plus fail closed `audit_logs` recording), paired with UI navigation guards and a global Active Company Switcher in `MainForm`, `AppSidebar`, and `AppHeader`.

## Rationale

Reasoning and options: see [rationale.md](rationale.md).

## Feature design

**Data model sketch**:

No new tables are added (still 22 mapped EF Core entities). Migration `v5_to_v6_authorization_and_cascades.sql` updates nullability and foreign key delete behaviors as follows:

| Table | Column / Constraint change | Delete behavior |
|---|---|---|
| `employees` | `company_id BIGINT NULL` (was `NOT NULL`); keep `ck_employees_role_credentials` and `ux_employees_email` | `FK (company_id) -> companies(company_id) ON DELETE SET NULL` |
| `employee_companies` | Composite PK `(employee_id, company_id)` unchanged | `employee_id ON DELETE CASCADE`; `company_id ON DELETE CASCADE` |
| `employee_salaries` | Unchanged | `employee_id ON DELETE CASCADE` |
| `employee_allowances` | Unchanged | `employee_id ON DELETE CASCADE` |
| `employee_deductions` | `created_by BIGINT NULL` (was `NOT NULL`) | `employee_id ON DELETE CASCADE`; `created_by ON DELETE SET NULL` |
| `deduction_schedules` | Unchanged | `deduction_id ON DELETE CASCADE` |
| `attendance_files` | `uploaded_by BIGINT NULL` (was `NOT NULL`) | `company_id ON DELETE CASCADE`; `uploaded_by ON DELETE SET NULL` |
| `attendance_imports` | Unchanged | `attendance_file_id ON DELETE CASCADE`; `matched_employee_id ON DELETE SET NULL` |
| `attendance` | `recorded_by BIGINT NULL` (was `NOT NULL`) | `employee_id ON DELETE CASCADE`; `company_id ON DELETE CASCADE`; `import_id ON DELETE SET NULL`; `recorded_by ON DELETE SET NULL` |
| `payrolls` | `created_by BIGINT NULL` (was `NOT NULL`) | `company_id ON DELETE CASCADE`; `created_by`, `approved_by`, `distributed_by ON DELETE SET NULL` |
| `payroll_details` | Unchanged | `payroll_id ON DELETE CASCADE`; `employee_id ON DELETE CASCADE` |
| `payroll_items` | Unchanged | `payroll_detail_id ON DELETE CASCADE`; `adjustment_id ON DELETE CASCADE`; `schedule_id ON DELETE SET NULL` |
| `payroll_adjustments` | `created_by BIGINT NULL` (was `NOT NULL`) | `employee_id ON DELETE CASCADE`; `origin_payroll_detail_id ON DELETE CASCADE`; `applied_payroll_id`, `created_by ON DELETE SET NULL` |
| `auth_sessions` | Unchanged | `employee_id ON DELETE CASCADE` |
| `password_reset_tokens` | Unchanged | `employee_id ON DELETE CASCADE` |
| `audit_logs` | Existing `company_id` FK altered from `RESTRICT` to `ON DELETE SET NULL`; mapped in `PayrollDbContext` | `employee_id ON DELETE SET NULL`; `company_id ON DELETE SET NULL` |

**State transitions**:
- **Employee (`role = 'EMPLOYEE'`)**: `ACTIVE` (assigned to an active `company_id`) <-> `INACTIVE` (Admin/Supervisor deactivates, OR assigned company is deleted/deactivated leaving `company_id IS NULL` or inactive). Reassignment by Admin to an active company transitions `INACTIVE` -> `ACTIVE` by default (unless Admin unchecks Active). Hard delete removes the row and cascades owned records.
- **Supervisor (`role = 'SUPERVISOR'`)**: `ACTIVE` (has at least one active company in `employee_companies`) <-> `INACTIVE` (Admin deactivates, OR last active assigned company is deleted/deactivated/unassigned, which also revokes all active `auth_sessions`). Assigning an active company transitions `INACTIVE` -> `ACTIVE` by default (unless Admin unchecks Active). Hard delete removes the row and cascades owned records.
- **Admin (`role = 'ADMIN'`)**: `ACTIVE` <-> `INACTIVE` (only another Admin can toggle; never self, never last active Admin; independent of company assignments).
- **Company**: `is_active = true` <-> `is_active = false` (deactivation triggers staff inactivation check) -> Hard Deleted (cascades operational rows, sets `employees.company_id = NULL`, cascades `employee_companies`, triggers staff inactivation and session revocation).

**Service and UI interface surface**:

| Service / Component | Method / Action | Key inputs | Key outputs | Auth requirement | Key errors |
|---|---|---|---|---|---|
| `IAuthorizationService` | `AuthorizeAsync` | `sessionToken:string`, `permission:Permission`, `targetCompanyId:long?` | `AuthorizationResult` (`Allowed`, `Denied`, `CompanyRevoked`, `SessionInvalidated`, refreshed `ActorContext`) | Authenticated active session (live DB check) | `SessionInvalidated`, `CompanyRevoked`, `Denied` (+ `ACCESS_DENIED` audit) |
| `IAuthorizationService` | `CanAccessModule` | `role:string`, `pageKey:string` | `bool` | In memory UI helper mirroring server matrix | Returns `false` for unknown keys or disallowed roles |
| `ICompanyService` | `ListAsync`, `CreateAsync`, `UpdateAsync`, `SetActiveAsync`, `DeleteAsync` | `companyId`, `companyName` (req, max 50), `isActive` | `CompanyDto` / `IReadOnlyList<CompanyDto>` / `DeleteCompanyResult` (counts of inactivated staff) | `ADMIN` only | `403 Denied`, `409 DuplicateName`, `404 NotFound` |
| `IUserAccountService` | `ListAsync`, `CreateAsync`, `UpdateAsync`, `SetActiveAsync`, `DeleteAsync` | `employeeId`, `employeeCode?` (auto generated `ADM-NNN`/`SUP-NNN` if blank), `fullName`, `email` (req), `role` (`ADMIN` or `SUPERVISOR`), `password` (create/reset), `assignedCompanyIds:IReadOnlyList<long>`, `isActive` | `UserAccountDto` | `ADMIN` only | `403 Denied`, `409 DuplicateEmail`, `422 SelfOrLastAdminProtected`, `422 InvalidPassword` |
| `IEmployeeService` | `ListAsync`, `CreateAsync`, `UpdateAsync`, `SetActiveAsync`, `ReassignCompanyAsync`, `DeleteAsync` | `employeeId`, `companyId`, `employeeCode`, `employeeName`, `email?`, `department?`, `salaryType`, `basicSalary`, `status` | `EmployeeDto` / `IReadOnlyList<EmployeeDto>` | `ADMIN` (all companies) or `SUPERVISOR` (active assigned company, `EMPLOYEE` role only, no `ReassignCompanyAsync`) | `403 Denied`, `409 DuplicateCode`, `404 NotFound`, `422 CrossCompanyOrRoleEscalation` |
| `IAttendanceImportService` | `ImportAsync` | `companyId`, `payrollPeriodId`, `filePath` | `AttendanceImportSummary` (`ImportedCount`, `FailedCount`, `RowErrors`) | `SUPERVISOR` (assigned `companyId` only) | `403 Denied`, `422 InvalidFileFormat` |
| `IPayrollService` / `IPayslipService` | `GeneratePayrollAsync`, `ListPayrollsAsync`, `GeneratePayslipAsync` | `companyId`, `payrollPeriodId`, `payrollId`, `employeeId?` | `PayrollSummaryDto`, payslip file bytes/path | `SUPERVISOR` (assigned `companyId` only) | `403 Denied`, `404 NotFound` |
| `IAuditLogQueryService` | `QueryAsync` | `module?`, `action?`, `companyId?`, `fromUtc?`, `toUtc?`, `page`, `pageSize` | `PagedResult<AuditLogDto>` | `ADMIN` only (read only) | `403 Denied` |
| `AppHeader` / `MainForm` | Company Switcher & `NavigateTo` | `selectedCompanyId`, `pageKey` | Reloads active page control or redirects on `SessionInvalidated` | Authenticated session | Forces logout on `SessionInvalidated`; switches company on `CompanyRevoked` |

**Value sourcing**:

| Action | Value produced / displayed | Source |
|---|---|---|
| `AuthorizationService.AuthorizeAsync` | Actor `EmployeeId`, `Role`, `Status`, `AssignedCompanyIds`, `SessionValid` | Live PostgreSQL query joining `auth_sessions` (matched by `SHA256(AppSession.SessionToken)` where `revoked_at IS NULL AND expires_at > nowUtc`) with `employees` and `employee_companies` joined with `companies` (`is_active = true`) |
| `AppHeader` Active Company Switcher | List of selectable companies and initial `ActiveCompanyId` | `AppSession.AssignedCompanies` (populated from `AuthenticationService.LoginAsync` and refreshed on `AuthorizeAsync`, ordered ascending by `company_name`; default is the first active company) |
| `CompanyService.DeleteAsync` / `SetActiveAsync` | Affected employees and supervisors to mark `INACTIVE` + sessions to revoke | Computed inside the same PostgreSQL transaction: `EMPLOYEE` rows with `company_id IS NULL` (or inactive company) and `SUPERVISOR` rows with `COUNT(active employee_companies) = 0`; revokes their open `auth_sessions` (`revoked_at = nowUtc`) |
| `UserAccountService.DeleteAsync` / `SetActiveAsync` / `UpdateAsync` | Self protection and last active Admin guard | Compares target `employeeId` against `ActorContext.EmployeeId`, and queries `COUNT(*) FROM employees WHERE role = 'ADMIN' AND status = 'ACTIVE'` inside the transaction |
| `EmployeeService.ReassignCompanyAsync` | Resulting `status` after reassignment | Input `keepInactive` flag (default `false`); if target company is active and `keepInactive` is `false`, sets `status = 'ACTIVE'` |
| `AttendanceImportService.ImportAsync` | Per row match result (`VALID`/`COMMITTED` vs `ERROR` with error reason) | Lookup in `employees` by normalized `employee_code`; row passes only if `employee.CompanyId == ActiveCompanyId && employee.Role == "EMPLOYEE" && employee.Status == "ACTIVE"`; otherwise recorded with status `ERROR` in `attendance_imports` with explicit reason |
| All mutating services + `AuthorizationService` denial | `audit_logs` row (`employee_id`, `company_id`, `module`, `action`, `table_name`, `record_id`, `old_values`, `new_values`, `created_at`) | `ActorContext.EmployeeId`, target `CompanyId`, module constant (`COMPANY`, `USER`, `EMPLOYEE`, `ATTENDANCE`, `PAYROLL`, `PAYSLIP`, `AUTHZ`), canonical action (`CREATE`, `UPDATE`, `DEACTIVATE`, `REACTIVATE`, `REASSIGN`, `DELETE`, `IMPORT`, `GENERATE_PAYROLL`, `DOWNLOAD_PAYSLIP`, `ACCESS_DENIED`), `table_name` (`"authorization"` for `ACCESS_DENIED`, `"employee_companies"` with `record_id = employeeId` for assignments), JSON snapshot excluding secrets, `DateTimeOffset.UtcNow` |

**Key invariants**:
- Every backend service action calls `IAuthorizationService.AuthorizeAsync` before reading or mutating domain data; UI visibility is convenience only, never the sole security boundary.
- Regular `EMPLOYEE` rows never have login credentials (`password_hash IS NULL`, enforced by PostgreSQL `ck_employees_role_credentials` and service validation) and can never log in.
- Every `SUPERVISOR` with zero active assigned companies and every `EMPLOYEE` with no active company (`company_id IS NULL` or `companies.is_active = false`) must have `status = 'INACTIVE'`.
- Admins are global and stay `ACTIVE` even with zero company assignments; the system must always retain at least one `ACTIVE` Admin, and no Admin can delete, deactivate, or demote themselves.
- `audit_logs` is strictly append only from the application and never cascade deleted when a company or user is removed.
- Sensitive fields (`password_hash`, raw passwords, session tokens, reset tokens) are never serialized into `audit_logs.old_values` or `audit_logs.new_values`.

**Security model** (Permission Matrix):

| Capability / Module | `ADMIN` | `SUPERVISOR` | `EMPLOYEE` |
|---|---|---|---|
| Sign in to desktop app | Allowed (if `ACTIVE`) | Allowed (if `ACTIVE` and >= 1 active company) | Denied (no credentials) |
| `SystemAdmin`: Companies CRUD (create, edit, deactivate, hard delete) | Allowed (all companies) | Denied | Denied |
| `SystemAdmin`: Users CRUD (Admins & Supervisors, company assignments) | Allowed (with self & last Admin guards) | Denied | Denied |
| `SystemAdmin`: Audit Logs (view & filter) | Allowed (read only, all companies) | Denied | Denied |
| `Employees`: Regular `EMPLOYEE` CRUD (create, edit, deactivate, hard delete) | Allowed (all companies) | Allowed (active assigned company only, `EMPLOYEE` role only) | Denied |
| `Employees`: Reassign employee to another company | Allowed (active or inactive employees anytime) | Denied | Denied |
| `Dashboard`, `Deductions`, `Attendance` (Excel upload), `Payroll`, `Payslips` | Denied (strict configuration only separation) | Allowed (active assigned company only) | Denied |

Compliance note: Payroll records contain employee Personally Identifiable Information (PII) and compensation data. Audit logging of all configuration changes, employee mutations, payroll operations, and access denials is mandatory and non negotiable.

**Critical test scenarios**:
- Happy path (Admin configuration & reassignment): Admin creates two companies, creates a Supervisor assigned to both, creates an employee, deletes one company (confirming that company's employees become `INACTIVE` while the Supervisor stays `ACTIVE` on the remaining company), then reassigns an `INACTIVE` employee to the surviving company (automatically becoming `ACTIVE`), verifies **AC-1**, **AC-5**, **AC-6**, **AC-7**.
- Happy path (Supervisor multi company workflow): Supervisor switches `ActiveCompanyId` between Company A and Company B, creates/updates/deactivates/hard deletes a regular `EMPLOYEE` in Company A, uploads an Excel attendance file, and generates payroll/payslip for Company A, verifies **AC-3**, **AC-7**, **AC-8**, **AC-9**.
- Failure case (company deletion & live session invalidation): Admin deletes the last active company assigned to a logged in Supervisor; the Supervisor becomes `INACTIVE`, their `auth_sessions` row is revoked, and their next service action returns `SessionInvalidated` and forces logout, verifies **AC-2**, **AC-5**, **AC-8**.
- Failure case (mixed company Excel upload): Supervisor for Company A uploads an Excel file containing 2 active Company A employees, 1 Company B employee, and 1 inactive Company A employee; only the 2 valid rows import while the other 2 are recorded with status `ERROR` in `attendance_imports`, verifies **AC-9**.
- Auth and permission (separation of duties & escalation prevention): Admin attempting `Attendance`, `Payroll`, or `Payslips` is denied with `ACCESS_DENIED` audit row; Supervisor attempting `SystemAdmin`, cross company employee edit, promoting an employee to `SUPERVISOR`, or editing another Supervisor is denied with `ACCESS_DENIED` audit row; Admin attempting to delete/deactivate themselves or the last active Admin is rejected; `EMPLOYEE` login attempt fails, verifies **AC-2**, **AC-3**, **AC-4**, **AC-6**, **AC-7**, **AC-10**.

## Build plan

Ordered in vertical end to end Tracer Bullet slices (no project build approach was recorded in `AGENTS.md`, so end to end slices are used as the default for production work):

1. Create PostgreSQL migration `docs/migrations/v5_to_v6_authorization_and_cascades.sql`, update `docs/payroll_schema_v4.sql` (or `v6` schema reference), and update EF Core entities and `PayrollDbContext` nullability plus `ON DELETE CASCADE` / `ON DELETE SET NULL` behaviors, satisfies **AC-1**.
2. Build `Permission`, `AuthorizationResult`, `ActorContext`, and `IAuthorizationService` / `AuthorizationService` with live PostgreSQL session, role, status, and active company verification plus `ACCESS_DENIED` audit logging, and update `AuthenticationService.LoginAsync` to enforce active company eligibility for Supervisors and populate `AppSession.AssignedCompanies` and `ActiveCompanyId`, satisfies **AC-2**, **AC-4**, **AC-8**.
3. Implement `ICompanyService` (`CompanyService`) with transactional hard delete and deactivation cascade rules (inactivating companyless employees and supervisors, revoking sessions, preserving `audit_logs`, and writing `COMPANY` audit entries), satisfies **AC-5**.
4. Implement `IUserAccountService` (`UserAccountService`) for Admin management of `ADMIN` and `SUPERVISOR` accounts, multi company `employee_companies` assignment, self/last Admin guards, auto reactivation on company assignment, and `USER` audit logging, satisfies **AC-6**.
5. Implement `IEmployeeService` (`EmployeeService`) supporting Admin full company CRUD + anytime active/inactive reassignment and Supervisor active company `EMPLOYEE` only CRUD (including deactivate and hard delete) with privilege escalation blocks and `EMPLOYEE` audit logging, satisfies **AC-7**.
6. Wire `MainForm`, `AppSidebar`, `AppHeader` (Supervisor global Active Company Switcher, hidden for Admins), `SystemAdminControl` (Companies, Users, and read only filterable Audit Logs tabs), and `EmployeeManagementControl` to the new services, handling `SessionInvalidated` forced logout and `CompanyRevoked` switcher refresh, satisfies **AC-3**, **AC-8**, **AC-10**.
7. Wire Supervisor operational services and screens (`AttendanceImportService` with per row active company isolation, Deductions, Payroll Processing, Payslip download, and Dashboard) to `IAuthorizationService` and `AppSession.ActiveCompanyId`, satisfies **AC-3**, **AC-9**.
8. Retire and delete legacy `Services/AdminStore.cs` and `Services/SessionContext.cs` (and any unused JSON admin models) after migrating all callers, and add comprehensive automated unit tests in `MCT.PayrollAttendance.Tests` covering all critical test scenarios, satisfies **AC-10**.

## Consequences

**Positive**:
- Single PostgreSQL source of truth eliminates drift between the old local JSON department file and the real multi company database.
- Strict Admin vs Supervisor separation of duties prevents accidental payroll execution by configuration admins and prevents supervisors from altering system settings or other companies.
- Live database authorization checks ensure deactivated users or unassigned supervisors lose access immediately without waiting for session expiry.
- Preserving `audit_logs` with `ON DELETE SET NULL` keeps a complete tamper evident trail even after companies or users are permanently deleted.

**Negative / tradeoffs**:
- Hard deleting a company or user permanently removes their payroll and attendance records via `ON DELETE CASCADE`; UI flows must enforce explicit destructive confirmation modals so operators do not erase payroll history by mistake.
- Live PostgreSQL verification on every authorized service action adds one lightweight indexed query per action (acceptable for a local network desktop WinForms app, though it requires PostgreSQL reachability during active work).
- Strict Admin configuration only separation means if a Supervisor is unavailable, an Admin cannot run payroll directly and must assign another Supervisor to that company first.

**Neutral**:
- Existing callers of `SessionContext` and `AdminStore` across WinForms pages must be updated in this rollout so no screen silently reads stale department data.
- `audit_logs` will grow faster now that every configuration, employee, and access denial event is recorded; pagination and filtering are built into the Audit Logs viewer.

## Follow-up

- [ ] Run `/audit` later to create root `AGENTS.md` recording the project's stack, build approach, and authorization conventions so future `/architect` and `/develop` runs pick them up automatically.
- [ ] Create a dedicated follow up spec for full PostgreSQL persistence of `payroll_periods`, `payrolls`, `payroll_details`, and `employee_deductions` calculation workflows.
- [ ] Consider adding a periodic `audit_logs` export or archival policy once production log volume grows.
