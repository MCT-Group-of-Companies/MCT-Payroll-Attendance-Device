# Project Scope

**Workflow:** Beta

## At a glance

| Feature | Status | Spec |
|---|---|---|
| Role based authorization and multi company access control | in-progress | [0003](../specs/0003-role-based-authorization/index.md) |
| Company management | in-progress | [0004](../specs/0004-company-management/index.md) |
| Create user account | in-progress | [0005](../specs/0005-create-user-account/index.md) |
| Employee form shifts, statutory benefits, and validation | in-progress | [0006](../specs/0006-employee-form-shifts-and-benefits/index.md) |
| Multi company assignments, withholding tax, editable employee code, and user account payroll fields | in-progress | [0007](../specs/0007-multi-company-withholding-and-account-fields/index.md) |
| Attendance and timekeeping import, cleaning, projected days, and adjustments | in-progress | [0008](../specs/0008-attendance-and-timekeeping/index.md) |
| Attendance page Supabase display and company scoped import refinements | in-progress | [0009](../specs/0009-attendance-page-and-import-refinements/index.md) |
| Payslip management | in-progress | [0010](../specs/0010-payslip-management/index.md) |

---

## Role based authorization and multi company access control (in-progress)

**Spec:** [0003](../specs/0003-role-based-authorization/index.md) · code in `src/MCT.PayrollAttendance/Services/Auth/`, `src/MCT.PayrollAttendance/Services/Admin/`, `src/MCT.PayrollAttendance/Services/Employees/`, `src/MCT.PayrollAttendance/Services/Attendance/`, `src/MCT.PayrollAttendance/Services/Operations/`, `docs/migrations/v5_to_v6_authorization_and_cascades.sql`

**Intent:** Enforce PostgreSQL backed role separation between System Admins (configuration only) and Supervisors (multi company operational access), block regular employees from login or account creation, apply database cascade and inactivation rules on company or user deletion, and retire legacy local JSON access stores.

**Done when:** Admins manage companies, users, employees (including anytime reassignment), and read only audit logs; Supervisors manage only regular employees, Excel attendance imports, deductions, payroll processing, and payslip downloads within their active assigned company; live database authorization enforces revocation immediately; and unit tests cover all acceptance criteria.

- [x] Design it (spec)
- [x] Build it: /develop role-based-authorization
  - [x] Database migration (`v5_to_v6_authorization_and_cascades.sql`), EF Core cascade and nullable updates, and `PayrollDbContext` alignment (AC-1)
  - [x] Centralized `AuthorizationService` with live PostgreSQL verification, `CompanyRevoked` and `SessionInvalidated` handling, and login eligibility updates (AC-2, AC-4, AC-8)
  - [x] Admin configuration services (`CompanyService`, `UserAccountService`, `EmployeeService`) with cascade inactivation, self/last Admin guards, and `audit_logs` tracking (AC-5, AC-6, AC-7)
  - [x] WinForms UI wiring (`MainForm`, `AppSidebar`, `AppHeader` company switcher, `SystemAdminControl` audit logs, Supervisor operational screens and `.xlsx` import scoping), legacy JSON store removal, and unit tests (AC-3, AC-8, AC-9, AC-10)
- [ ] Verify it: /check verify role-based-authorization
- [ ] Test it: /test role-based-authorization

---

## Company management (in-progress)

**Spec:** [0004](../specs/0004-company-management/index.md) · code in `src/MCT.PayrollAttendance/Data/Repositories/CompanyRepository.cs`, `src/MCT.PayrollAttendance/Services/Admin/`, `src/MCT.PayrollAttendance/Forms/Validation/CompanyFormValidator.cs`, `src/MCT.PayrollAttendance/Forms/Modals/`, `src/MCT.PayrollAttendance/Forms/Pages/SystemAdminControl.cs`

**Intent:** Separate company management across repository, validator, service, and modal layers while hardening rename, deactivation/reactivation, and permanent deletion with Admin only authorization, PostgreSQL row locking, and typed delete confirmation.

**Done when:** Admins can safely rename, deactivate, reactivate, and permanently delete companies with inline modal feedback and exact name delete confirmation, non Admins are denied and audited, and unit tests cover all acceptance criteria.

- [x] Design it (spec)
- [x] Build it: /develop company-management
  - [x] Case insensitive unique index migration and `ICompanyRepository` / `CompanyRepository` with `FOR UPDATE` row locking (AC-1, AC-4, AC-5, AC-6)
  - [x] Frontend and backend validators (`CompanyFormValidator`, `CompanyValidator`) with control character and length checks (AC-1, AC-3)
  - [x] Refactored `CompanyService` with Admin only `AuthorizationService`, transaction ordering, no op guards, `CompanyId == null` fix, and `audit_logs` (AC-2, AC-4, AC-5, AC-6)
  - [x] Upgraded `CompanyEditorModal`, `DeleteCompanyConfirmModal`, `SystemAdminControl` error handling/refresh, and SQLite unit tests (AC-7, AC-8)
- [ ] Verify it: /check verify company-management
- [ ] Test it: /test company-management

---

## Create user account (in-progress)

**Spec:** [0005](../specs/0005-create-user-account/index.md) · code in `src/MCT.PayrollAttendance/Services/Admin/UserAccountService.cs`, `src/MCT.PayrollAttendance/Services/Auth/`, `src/MCT.PayrollAttendance/Services/Email/`, `src/MCT.PayrollAttendance/Forms/Modals/AdminModals.cs`, `src/MCT.PayrollAttendance/Forms/Modals/UserCreatedSuccessModal.cs`, `src/MCT.PayrollAttendance/Forms/Pages/SystemAdminControl.cs`

**Intent:** Generate strong 12 character temporary passwords emailed via the Supabase Edge Function Brevo relay with 72 hour expiration and first login rotation, while giving Admins clear inline error feedback, a design token success modal, and reliable database persistence with clean failure recovery.

**Done when:** Admins create and edit accounts inside an async modal with busy and inline error states, successful creation persists cleanly to PostgreSQL and displays `UserCreatedSuccessModal` using `AppTheme` tokens without exposing plaintext passwords, database and Supabase Auth errors surface diagnostic messages with compensating cleanup, and unit tests cover all acceptance criteria.

- [x] Design it (spec)
- [x] Build it: /develop create-user-account
  - [x] Temporary password lifecycle migration (`AddEmployeeTempPasswordLifecycle`), secure password generator, Brevo HTML email builder, and compensating delete rollback in `UserAccountService` (AC-1, AC-2, AC-3, AC-4, AC-5)
  - [x] First login forced password rotation (`FirstLoginPasswordModal`, `UpdateOwnPasswordAsync`), Forgot Password wiring, and Admin `Resend Credentials` flow (AC-6, AC-7, AC-8)
  - [x] Structured PostgreSQL exception handling with Auth cleanup in `UserAccountService.CreateAsync` and nested `detail` error parsing in `SupabaseAuthClient` (AC-11, AC-12)
  - [x] Async `UserAccountEditorModal` with busy state and inline error banner, design token `UserCreatedSuccessModal`, `SystemAdminControl` refresh guards, migration check, and unit tests (AC-9, AC-10, AC-11, AC-12)
- [ ] Verify it: /check verify create-user-account
- [ ] Test it: /test create-user-account

---

## Employee form shifts, statutory benefits, and validation (in-progress)

**Spec:** [0006](../specs/0006-employee-form-shifts-and-benefits/index.md) · code in `src/MCT.PayrollAttendance/Forms/Modals/AddEmployeeModal.cs`, `src/MCT.PayrollAttendance/Forms/Validation/EmployeeFormValidator.cs`, `src/MCT.PayrollAttendance/Services/Employees/`, `src/MCT.PayrollAttendance/Data/Repositories/EmployeeRepository.cs`, `src/MCT.PayrollAttendance/Forms/Pages/EmployeeManagementControl.cs`

**Intent:** Remove Position, Contact Number, and Employment Type from Add and Edit Employee, add Shift (Morning or Night), CashBond, and Others in Statutory Benefits, enforce frontend and backend validations with clean layer separation, and align PostgreSQL and EF Core storage to every form field.

**Done when:** Add and Edit Employee and Employee Management reflect the updated fields, frontend and backend validators enforce all field rules, PostgreSQL stores `date_hired`, `shift`, `working_days`, and all 5 `employee_benefits` flags and amounts with unique non null emails, modal errors display inline without closing, and unit tests cover all acceptance criteria.

- [x] Design it (spec)
- [x] Build it: /develop employee-form-shifts-and-benefits
  - [x] PostgreSQL migration, `EmployeeEntity` / `EmployeeBenefitsEntity`, `PayrollDbContext`, `UserAccountService` alignment, and `DbContextModelTests` (AC-2, AC-7)
  - [x] `IEmployeeRepository` extraction, `EmployeeRecord` / `EmployeeDto` updates, `EmployeeValidator`, and `EmployeeService` business and auth rules (AC-2, AC-5, AC-7, AC-8)
  - [x] `EmployeeFormValidator` and async `AddEmployeeModal` refactor with Shift, CashBond, Others, busy state, and inline error banner (AC-1, AC-2, AC-4, AC-6)
  - [x] `EmployeeManagementControl` columns/filters, remaining caller alignment, and unit tests (AC-3, AC-4, AC-5, AC-6, AC-7, AC-8)
- [ ] Verify it: /check verify employee-form-shifts-and-benefits
- [ ] Test it: /test employee-form-shifts-and-benefits

---

## Multi company assignments, withholding tax, editable employee code, and user account payroll fields (in-progress)

**Spec:** [0007](../specs/0007-multi-company-withholding-and-account-fields/index.md) · code in `src/MCT.PayrollAttendance/Data/`, `src/MCT.PayrollAttendance/Services/`, `src/MCT.PayrollAttendance/Forms/`

**Intent:** Move all company assignments for Employees, Supervisors, and Admins into `employee_companies` (dropping `employees.company_id`), add Withholding Tax to Statutory Benefits, make Employee Code system generated on create and editable on edit, and add payroll and benefit fields to the User Account modal.

**Done when:** PostgreSQL and EF Core use `employee_companies` as the sole company link with `withholding_tax` on `employee_benefits` and `ux_employees_code_lower`; Add/Edit Employee, Reassign Employee Company, and Create/Edit User Account support multi company selection, editable Employee Code on edit, and all 6 Statutory Benefits; Supervisor and Company inactivation guards hold; and unit tests cover all acceptance criteria.

- [x] Design it (spec)
- [ ] Build it: /develop multi-company-withholding-and-account-fields
  - [ ] Migration to backfill and drop `employees.company_id`, add `withholding_tax` columns, add `ux_employees_code_lower`, and align `PayrollDbContext`, entities, session/auth models, `DatabaseSeeder`, and `docs/payroll_schema_v4.sql` (AC-1, AC-2, AC-6)
  - [ ] Repository and service updates (`EmployeeRepository`, `CompanyRepository`, `AttendanceRepository`, `EmployeeService`, `CompanyService`, `AuthorizationService`) for `employee_companies`, editable `EmployeeCode`, Withholding Tax, and `FOR UPDATE` guards (AC-1, AC-2, AC-3, AC-4, AC-6, AC-7)
  - [ ] `UserAccountService` and `EmployeeFormValidator` updates for User Account payroll/benefit fields and pre Auth validation (AC-1, AC-2, AC-5, AC-8)
  - [ ] Shared `EmployeePayrollFieldsControl`, `AddEmployeeModal`, `ReassignEmployeeCompanyModal`, `UserAccountEditorModal`, management grid updates, and unit tests (AC-1, AC-2, AC-3, AC-4, AC-5, AC-7, AC-8)
- [ ] Verify it: /check verify multi-company-withholding-and-account-fields
- [x] Test it: /test multi-company-withholding-and-account-fields

---

## Attendance and timekeeping import, cleaning, projected days, and adjustments (in-progress)

**Spec:** [0008](../specs/0008-attendance-and-timekeeping/index.md) · code in `src/MCT.PayrollAttendance/Data/`, `src/MCT.PayrollAttendance/Services/Attendance/`, `src/MCT.PayrollAttendance/Services/Auth/`, `src/MCT.PayrollAttendance/Services/Payroll/`, `src/MCT.PayrollAttendance/Forms/Pages/AttendanceTimekeepingControl.cs`, `src/MCT.PayrollAttendance/Forms/Modals/`

**Intent:** Stream biometric Card Report Excel exports (`.xls` and `.xlsx`) and flat CSV/Excel files into lean PostgreSQL staging rows for interactive cleaning before committing, prune staging rows on commit, retain original files in a private Supabase Storage bucket with adaptive GZip compression and `SECURITY DEFINER` row level security, surface dynamic unconfirmed days from `working_days`, support projected attendance reconciliation, safely reopen Approved cutoffs, and record post distribution adjustments in `payroll_adjustments`.

**Done when:** Supervisors upload, detect duplicates, clean, and commit Card Report and CSV/Excel files with automatic `attendance_imports` pruning and lossless original file downloads; `PunchMetrics` computes deduplicated `ot_in`/`ot_out` and night minutes; Summary Review and `ReleaseAsync` enforce dynamic unconfirmed day checks; Approved cutoffs reopen cleanly while Distributed cutoffs stay locked behind `payroll_adjustments` adjustments; Supervisor company isolation holds; and unit tests cover `AC-1` through `AC-16`.

- [x] Design it (spec)
- [x] Build it: /develop attendance-and-timekeeping
  - [x] PostgreSQL migration (`v10_to_v11_attendance_staging_and_adjustments.sql`), `payroll_schema_v4.sql` sync, `PayrollDbContext` FK delete behavior alignment, `attendance_adjustment_details`, `payroll_details.daily_rate`, and Supabase Storage `attendance-files` bucket + `SECURITY DEFINER` RLS SQL (AC-1, AC-3, AC-4, AC-8, AC-15)
  - [x] Pluggable `ExcelDataReader` Card Report and tabular CSV/Excel parsers plus `PunchMetrics` and `AttendanceRecalculator` overtime union (`ot_in`/`ot_out`) support (AC-1, AC-9)
  - [x] `SupabaseAuthClient` JWT refresh, adaptive GZip `SupabaseStorageClient`, and refactored `AttendanceImportService` staging, duplicate SHA256 check, cleaning, `Serializable` commit/pruning, manual edits, and full `APPROVED` reopen cleanup (AC-2, AC-3, AC-4, AC-5, AC-6, AC-7, AC-8, AC-10, AC-14, AC-16)
  - [x] Dynamic `UNCONFIRMED` (`working_days`), projected attendance reconciliation, Summary Review, `PayrollRunService.ReleaseAsync` unconfirmed guard, `payroll_adjustments` post distribution adjustments, 4 tab `AttendanceTimekeepingControl` UI, and xUnit tests (AC-11, AC-12, AC-13, AC-15, AC-16)
- [ ] Verify it: /check verify attendance-and-timekeeping
- [ ] Test it: /test attendance-and-timekeeping

---

## Attendance page Supabase display and company scoped import refinements (in-progress)

**Spec:** [0009](../specs/0009-attendance-page-and-import-refinements/index.md) · code in `src/MCT.PayrollAttendance/Data/`, `src/MCT.PayrollAttendance/Services/Attendance/`, `src/MCT.PayrollAttendance/Forms/Pages/AttendanceTimekeepingControl.cs`, `src/MCT.PayrollAttendance/Forms/Modals/`, `src/MCT.PayrollAttendance/Controls/MctTableHelper.cs`

**Intent:** Display strictly persisted Supabase rows on Daily Attendance and only employees with saved attendance on Summary Review (with a missing active roster banner and Projected Days button), filter Excel and CSV imports strictly by active company employee code before Storage upload, allow dates before employee hire date cleanly, group Import and Clean to one row per employee with a full daily punch drill down modal and one click employee removal, and fix `CellButtonClick` across all Attendance grids.

**Done when:** Daily Attendance and Summary Review show strictly saved Supabase records for the cutoff, Summary Review includes Projected Days backed by active company employees and a missing active roster banner, Excel and CSV imports skip non active company rows and accept pre hire dates cleanly, Import and Clean shows one row per employee (`EMPLOYEE`, `TOTAL PRESENT`, `TOTAL ABSENT`, `STATUS`, `CLEAN`) opening `StagedEmployeeAttendanceModal` on click and deleting mistaken employees via `RemoveStagedEmployeeAsync`, all Attendance `CellLink` actions work via `CellButtonClick`, and unit tests cover `AC-1` through `AC-12`.

- [x] Design it (spec)
- [x] Build it: /develop attendance-page-and-import-refinements
  - [x] Initial pass: additive migration (`v11_to_v12_attendance_import_metrics.sql`), strict active company `employee_code` filtering and `skipped_row_count` / `late_minutes`, Daily Attendance Supabase only view with `LATE` and `RecordAttendanceModal`, and 1st/2nd Timezone labels (AC-1, AC-2, AC-3, AC-4, AC-5, AC-8)
  - [x] Service updates: allow dates before hire date in `ValidateStagedRows`, post hire `TotalAbsent` + per date deduplication + preserved flat CSV `LateMinutes`, `RemoveStagedEmployeeAsync` (matched/unmatched + zero row draft duplicate handling), and saved only `GetAttendanceSummaryAsync` with `ActiveEmployeesWithoutAttendance` (AC-6, AC-9, AC-10, AC-11)
  - [x] Grouped employee Import and Clean grid (`EMPLOYEE`, `TOTAL PRESENT`, `TOTAL ABSENT`, `STATUS`, `CLEAN` with `Edit` and `Remove`), `StagedEmployeeAttendanceModal` daily drill down and editor wiring, and `CellButtonClick` fixes across all Attendance grids (AC-5, AC-6, AC-7, AC-10)
  - [x] Summary Review Projected Days toolbar button backed by `EmployeeService.ListAsync`, missing active roster info banner, and synced `Summary Review (N!)` badge (AC-1, AC-11, AC-12)
  - [x] Automated xUnit tests covering pre hire dates, staged employee removal, saved only Summary Review, and advance Projected Days alongside AC-1 to AC-8 (AC-1, AC-2, AC-3, AC-4, AC-5, AC-6, AC-7, AC-8, AC-9, AC-10, AC-11, AC-12)
- [ ] Verify it: /check verify attendance-page-and-import-refinements
- [ ] Test it: /test attendance-page-and-import-refinements

---

## Payslip management (in-progress)

**Spec:** [0010](../specs/0010-payslip-management/index.md) · code in `src/MCT.PayrollAttendance/Services/Payroll/`, `src/MCT.PayrollAttendance/Services/PayslipDocumentService.cs`, `src/MCT.PayrollAttendance/Forms/Pages/PayslipManagementControl.cs`, `src/MCT.PayrollAttendance/Forms/Pages/EmployeeProfilePages.cs`

**Intent:** Keep released payslips unchanged for good, mark unreleased ones as DRAFT, download and print one or many payslips on any PC, and search all past payslips of the active company in one place.

**Done when:** Payslips show the details saved at approval, PDF works without a Windows printer, batches come out as one PDF or print job, every download and print is recorded before it starts, the History tab reaches all past cutoffs, people and companies with released pay cannot be permanently deleted, and tests cover `AC-1` through `AC-16`.

- [x] Design it (spec)
- [ ] Build it: /develop payslip-management
  - [ ] Saved payslip details, upgrade script, and database approval and delete checks (AC-1, AC-2, AC-3, AC-6, AC-14, AC-16)
  - [x] Payslip service with permission, freshness, and audit entry before output (AC-11, AC-12, AC-13)
  - [x] Shared PDF and print layout with DRAFT mark and paging, used for single download and print (AC-4, AC-5, AC-6, AC-7, AC-9, AC-15)
  - [x] Batch PDF, batch print, and Export Summary through the service (AC-8, AC-11)
  - [x] History tab, delete messages, and audit log filter (AC-10, AC-11, AC-13, AC-16)
- [ ] Verify it: /check verify payslip-management
- [ ] Test it: /test payslip-management

## Deferred

- PostgreSQL persistence for `payroll_periods`, `payrolls`, `payroll_details`, and `employee_deductions` calculation workflows (from spec 0003)
- Periodic `audit_logs` export and archival policy (from spec 0003)
- Consume `PENDING` `payroll_adjustments` rows (including `ATTENDANCE` adjustments) inside `PayrollComputationService` / `PayrollRunService` during payroll generation (from spec 0008)
- Company code in payslip IDs, for employees paid by two companies in one cutoff (from spec 0010)
- Payslip year to date totals, company address and logo, and sending by email (from spec 0010)
