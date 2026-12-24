# 0007. Multi company assignments, withholding tax, editable employee code, and user account payroll fields

**Date**: 2026-12-24
**Status**: In Progress

## Summary

This enhancement updates Add and Edit Employee, Reassign Employee Company, and Add and Edit User Account so every employee, Supervisor, and Admin can belong to one or more companies stored solely in `employee_companies`. It removes reliance on the single `employees.company_id` column, adds Withholding Tax to Statutory Benefits, and makes Employee Code editable in Add and Edit Employee with automatic generation when left blank. It also adds Basic Salary, Shift, Date Hired, Working Days, and all six Statutory Benefits to the User Account modal so Admin and Supervisor payroll records stay complete from either screen.

Reasoning and options: see [rationale.md](rationale.md).

## Requirements

**User stories**:
- As an Admin or Supervisor, I want to assign an employee to multiple companies, edit their Employee Code, and record Withholding Tax under Statutory Benefits so payroll and company records match real staffing.
- As an Admin, I want to assign multiple companies to Employees, Supervisors, and Admins in Reassign Employee Company and manage payroll details directly inside Create and Edit User Account so I do not have to switch between screens.
- As a Supervisor, I want to manage regular employees inside my assigned companies without accidentally altering companies I do not belong to.

**Acceptance criteria**:
- **AC-1**: Add and Edit Employee (`AddEmployeeModal`) adds a sixth Statutory Benefits item, `Withholding Tax`, with a checkbox (unchecked by default in Add mode) and a Monthly Amount (PHP) numeric input (`0.00` by default, disabled and reset to `0.00` when unchecked, `>= 0` when checked), persists `has_withholding_tax` and `withholding_tax_amount` in `employee_benefits`, exposes `HasWithholdingTax` and `WithholdingTaxAmount` on `EmployeeDto` and `EmployeeRecord`, and uses `withholding_tax_amount` in `EmployeeService.GetProfileAsync` and `PayslipDocumentService` when `has_withholding_tax` is true (falling back to the existing formula when unchecked).
- **AC-2**: On Create Employee (`AddEmployeeModal` Add mode) and Create User Account (`UserAccountEditorModal` Create mode), `Employee Code` is system generated (`EMP-YYYY-NNN` for employees via `IEmployeeRepository.GetNextEmployeeCodeAsync`, `ADM-NNN` / `SUP-NNN` for Admins and Supervisors, with retry on `23505` collision) and not manually entered. On Edit Employee and Edit User Account, `Employee Code` is editable (2 to 50 characters, alphanumeric plus `-` and `_`, no spaces or commas, trimmed and uppercased, and checked against `ux_employees_code_lower` for case insensitive uniqueness). `employee_id` (`bigint`) remains the primary key (never `employee_code`); historical `attendance_imports.employee_code` remains a snapshot, and `UpsertAsync` matches by `EmployeeId` rather than `EmployeeCode`.
- **AC-3**: Add and Edit Employee (`AddEmployeeModal`) replaces the single Company dropdown with a multi select active company checklist requiring at least 1 selected company for `ACTIVE` records (`INACTIVE`, `RESIGNED`, and `TERMINATED` records may save with 0 companies). When an Admin opens Add or Edit Employee, all active companies are selectable. When a Supervisor opens Add Employee, the checklist is pre selected and locked to their active assigned company; when a Supervisor opens Edit Employee, only companies in the Supervisor's server side `AssignedCompanyIds` are interactive while any other companies already assigned to that employee are preserved untouched via a `FOR UPDATE` transaction merge. Supervisors cannot deactivate or delete an employee who also belongs to companies outside their assigned set (`Forbidden`).
- **AC-4**: Reassign Employee Company (`ReassignEmployeeCompanyModal`, accessible from both `EmployeeManagementControl` and `SystemAdminControl`) supports `EMPLOYEE`, `SUPERVISOR`, and `ADMIN` records, replaces the single Company dropdown with a multi select checklist of active companies (pre checking all current active companies, at least 1 required), preserves the `Keep employee INACTIVE after reassignment` option for `INACTIVE` regular employees, auto reactivates `INACTIVE` Supervisors and Admins (syncing Supabase Auth `isActive: true`), updates `IEmployeeService.ReassignCompanyAsync` to accept `IReadOnlyList<long> targetCompanyIds`, and saves all selected links to `employee_companies` with `audit_logs` diffs.
- **AC-5**: Create and Edit User Account (`UserAccountEditorModal`) enables the multi company checklist for both `ADMIN` and `SUPERVISOR` (at least 1 active company required for `ACTIVE` accounts; Admins keep full system access regardless of assigned companies), auto generates `EmployeeCode` (`ADM-NNN` / `SUP-NNN`) on Create while making `EmployeeCode` editable on Edit, and adds `Basic Salary` (required `> 0`), `Shift` (`Morning` or `Night`), `Date Hired`, `Working Days`, and all 6 `Statutory Benefits` (`SSS`, `PhilHealth`, `Pag-IBIG`, `CashBond`, `Others`, `Withholding Tax`) in both Create and Edit modes using a shared `EmployeePayrollFieldsControl`, `EmployeeFormValidator`, and `EmployeeValidator` (`requireEmail: true`, run before Supabase Auth creation). `SalaryType` defaults to `MONTHLY` on Create and preserves the existing value on Edit; `UserAccountService.UpdateAsync` no longer deletes `employee_companies` rows for `ADMIN`.
- **AC-6**: PostgreSQL and EF Core backfill any existing non null `employees.company_id` values into `employee_companies` (and link any companyless existing `ADMIN`s to all active companies), drop `employees.company_id` and `CompanyEntity.Employees`, remove `HomeCompanyId` from `AuthenticatedUser` and `ActorContext`, replace `CompanyId`/`CompanyName` on `EmployeeDto`/`EmployeeRecord` with `AssignedCompanies` and comma separated `CompanyNames` (filtering by `CompanyIds` instead of string equality), pass the import `companyId` directly in `AttendanceRepository.UpsertBatchAsync`, write `activeCompanyId` or `null` to `audit_logs.company_id`, and sync `docs/payroll_schema_v4.sql`.
- **AC-7**: When an Admin deactivates or deletes a company in `CompanyService`, `CompanyService` locks active `ADMIN` rows (`FOR UPDATE`) and rejects with `ValidationError` (rolling back the transaction) if the action would leave the last active Admin or the acting Admin with zero active companies. Otherwise, an assigned employee (`EMPLOYEE`, `SUPERVISOR`, or `ADMIN`) is marked `INACTIVE` only when they have zero remaining active assigned companies in `employee_companies`; any inactivated non last Admin also has their `auth_sessions` revoked and Supabase Auth set to `isActive: false`.
- **AC-8**: `EmployeeManagementControl` lists regular `EMPLOYEE` rows for the active company (or all companies for Admin) and displays only the active or Supervisor assigned companies to Supervisors so other companies do not leak; `SystemAdminControl` displays comma separated assigned company names for Admins and Supervisors. `AddEmployeeModal` and `UserAccountEditorModal` surface duplicate `employee_code`, duplicate `employee_email`, or validation failures inline without closing, and `AuthorizationService` continues to enforce Admin only access for User Account management and Reassign Employee Company.

## Decision

**Chosen option**: Option 1: Cut over to `employee_companies` as the sole company membership store, extend `employee_benefits` with Withholding Tax, and share validation across Employee and User Account modals.

Backfill and drop `employees.company_id`, add `has_withholding_tax` and `withholding_tax_amount` to `employee_benefits`, enforce a case insensitive unique index on `employee_code`, and update `AddEmployeeModal`, `ReassignEmployeeCompanyModal`, and `UserAccountEditorModal` to use `EmployeeFormValidator` and `EmployeeValidator` uniformly.

**Implementation skills**: `mct-design-engineer` (`.agents/skills/mct-design-engineer/`) · `supabase-postgres-best-practices` (`C:/Users/User/.gemini/config/skills/supabase-postgres-best-practices/`)

## Feature design

**Data model sketch**:

| Entity | Key fields | Types and nullability | Constraints and relationships |
|---|---|---|---|
| `employees` (modified) | `employee_id` (PK), `employee_code`, `employee_name`, `employee_email`, `status`, `role`, `date_hired`, `shift`, `working_days` | Drop `company_id`; `employee_code VARCHAR(50) NOT NULL` | Functional unique index `ux_employees_code_lower` on `LOWER(btrim(employee_code))`; 1:N to `employee_companies` |
| `employee_companies` (existing, sole source) | `employee_id` (PK, FK), `company_id` (PK, FK), `created_at` | `BIGINT NOT NULL`, `TIMESTAMPTZ NOT NULL` | Composite PK (`employee_id`, `company_id`), `ON DELETE CASCADE` on both FKs |
| `employee_benefits` (extended) | Existing 5 benefits plus `has_withholding_tax`, `withholding_tax_amount` | `has_withholding_tax BOOLEAN NOT NULL DEFAULT false`, `withholding_tax_amount NUMERIC(15,2) NOT NULL DEFAULT 0` | `CHECK (withholding_tax_amount >= 0)`; unchecked zeroing enforced in `EmployeeValidator` and `EmployeeService` |
| `employee_salaries` (existing) | `salary_info_id` (PK), `employee_id` (FK), `salary_type`, `basic_salary` | `NUMERIC(15,2) NOT NULL` | 1:1 with `employees` (`ON DELETE CASCADE`), `BasicSalary > 0` enforced in validators |

**Service and UI surface**:

| Layer / Class | Responsibility | Key inputs | Key outputs / errors |
|---|---|---|---|
| `Forms/Validation/EmployeeFormValidator.cs` | Shared frontend validation for Employee and User Account payroll fields | `EmployeeCode`, `FullName`, `Email`, `CompanyIds`, `Shift`, `Status`, `DateHired`, `BasicSalary`, `WorkingDays`, 6 benefit pairs | `EmployeeFormValidationResult` (field errors and normalized `EmployeeFormInput`) |
| `Forms/Modals/AddEmployeeModal.cs` | Multi company checklist, editable `EmployeeCode`, `Withholding Tax`, Supervisor company preservation | `EmployeeRecord?`, `IReadOnlyList<CompanyDto>`, `supervisorAssignedCompanyIds`, `activeCompanyId` | Async submit via `EmployeeService`, inline error banner on `ValidationError` or `Conflict` |
| `Forms/Modals/AdminModals.cs` (`ReassignEmployeeCompanyModal`) | Multi company checklist for `EMPLOYEE`, `SUPERVISOR`, and `ADMIN` | `EmployeeDto` or `UserAccountDto`, `IReadOnlyList<CompanyDto>` | `SelectedCompanyIds` (at least 1 required), `KeepInactive` |
| `Forms/Modals/AdminModals.cs` (`UserAccountEditorModal`) | Adds `BasicSalary`, `Shift`, `DateHired`, `WorkingDays`, and 6 `Statutory Benefits`; enables companies for `ADMIN` and `SUPERVISOR` | `IReadOnlyList<CompanyDto>`, `UserAccountDto?`, async create/update callbacks | Validates via `EmployeeFormValidator`, persists employee, salary, benefits, and `employee_companies` |
| `Services/Employees/EmployeeValidator.cs` & `EmployeeService.cs` | Trim/uppercase `EmployeeCode`, uniqueness check, Supervisor company merge rule, `employee_companies` sync | `sessionToken`, `CreateEmployeeRequest` / `UpdateEmployeeRequest` / `ReassignCompaniesRequest` | `ServiceResult<EmployeeDto>` (`ValidationError`, `Conflict`, `Forbidden`, `NotFound`) |
| `Services/Admin/UserAccountService.cs` & `CompanyService.cs` | Persist user payroll fields, multi company links for `ADMIN`/`SUPERVISOR`, and zero active company inactivation rule | `CreateUserRequest`, `UpdateUserRequest`, `DeactivateCompany` / `DeleteCompany` | `ServiceResult<UserAccountDto>`, `ServiceResult`, `audit_logs` entries |

**Value sourcing**:

| Action | Value produced / displayed | Source |
|---|---|---|
| Add Employee & Create User Account (`EmployeeCode`) | Stored `employee_code` | System generated on create (`EMP-YYYY-NNN` via `GetNextEmployeeCodeAsync` for employees, `ADM-NNN`/`SUP-NNN` for Admins/Supervisors); `employee_id` stays the primary key |
| Edit Employee & Edit User Account (`EmployeeCode`) | Stored `employee_code` | Editable required input (2 to 50 chars, alphanumeric/`-`/`_`), trimmed and uppercased, checked against `ux_employees_code_lower` |
| Edit Employee (Supervisor) | Final `employee_companies` set | Server side `FOR UPDATE` merge of `auth.Actor.AssignedCompanyIds` checked selections and existing links outside `auth.Actor.AssignedCompanyIds` |
| Add/Edit Employee & User Account (`Withholding Tax`) | `has_withholding_tax`, `withholding_tax_amount` | Checkbox state and decimal input; forced to `false` and `0.00m` when unchecked; feeds profile and payslip views when checked |
| Reassign Employee Company | Updated `employee_companies` rows and `Status` | Selected `CompanyIds` (at least 1), `KeepInactive` for `INACTIVE` regular employees, auto reactivation for `INACTIVE` Admins/Supervisors |
| Company Deactivate / Delete | Employee `Status` | `FOR UPDATE` last/self Admin guard first; otherwise set `INACTIVE` only when remaining active companies in `employee_companies` is `0` |
| User Account Create / Edit | `EmployeeCode`, `BasicSalary`, `Shift`, `DateHired`, `WorkingDays`, 6 benefits, `AssignedCompanies` | Direct inputs in `UserAccountEditorModal` via shared `EmployeePayrollFieldsControl` (`BasicSalary > 0` required; Create defaults: `ADM-`/`SUP-` auto code, `MONTHLY`, `MORNING`, `Today`, `0111110`, benefits `0.00`) |
| Audit & Attendance writes | `audit_logs.company_id`, `attendances.company_id` | `activeCompanyId` or `null` for `audit_logs`; import `companyId` parameter in `AttendanceRepository.UpsertBatchAsync` |

**Key invariants**:
- Every active `EMPLOYEE`, `SUPERVISOR`, and `ADMIN` must have at least 1 company row in `employee_companies` on create, update, or reassignment.
- `employee_code` is trimmed, uppercased, non blank, and unique case insensitively across all rows in `employees`.
- When `has_withholding_tax` is `false`, `withholding_tax_amount` is always persisted as `0.00m`.
- Supervisors cannot add or remove companies they are not assigned to when editing an employee.

**Security model**:
- `ADMIN` only: `UserAccountEditorModal` (Create/Edit User Account), `ReassignEmployeeCompanyModal`, company deactivation/deletion, and changing `ADMIN`/`SUPERVISOR` company assignments. Admins keep global system access even when assigned to specific companies.
- `SUPERVISOR`: can create and edit only regular `EMPLOYEE` records linked to their active company; company selection on Add is locked to the active company, and Edit preserves any non Supervisor company links.
- `EMPLOYEE`: cannot sign in (`role = 'EMPLOYEE' AND auth_user_id IS NULL`).

**Critical test scenarios**:
- Happy path: Admin creates an employee (system generated `EmployeeCode`, 2 companies, and `Withholding Tax = 1500.00`), then edits `EmployeeCode` and companies -> code auto generates on Add, updates on Edit without changing `employee_id`, and all values reload from `employee_companies` and `employee_benefits`, verifies **AC-1**, **AC-2**, **AC-3**.
- Happy path (User Account & Reassign): Admin creates a Supervisor and an Admin with 2 companies, `BasicSalary = 35000`, `NIGHT` shift, `WorkingDays = 0111110`, and `Withholding Tax = 1200`, then reassigns an employee to 2 companies via `ReassignEmployeeCompanyModal` -> all fields and links persist, verifies **AC-4**, **AC-5**, **AC-6**.
- Failure case: Submitting a duplicate `EmployeeCode` (different casing) or 0 companies keeps the modal open with an inline error banner, verifies **AC-2**, **AC-3**, **AC-8**.
- Failure case (Company inactivation): Deactivating 1 of 2 active companies keeps the employee `ACTIVE`; deactivating the last active company marks the employee `INACTIVE`, verifies **AC-7**.
- Auth/permission: Supervisor editing a multi company employee only toggles companies they belong to while preserving the other assigned company, and Supervisor cannot invoke `ReassignEmployeeCompany` or `UserAccountEditor`, verifies **AC-3**, **AC-8**.

## Build plan

No project build approach was recorded in `AGENTS.md` or `docs/scope/scope.md`; assuming end to end Tracer Bullet slices so each layer builds cleanly from schema and repositories up through services, UI, and tests.

1. Create EF Core + PostgreSQL migration to backfill `employees.company_id` into `employee_companies`, link companyless existing `ADMIN`s to active companies, drop `IX_employees_employee_code` and `employees.company_id`, add `has_withholding_tax` and `withholding_tax_amount` to `employee_benefits`, and create `ux_employees_code_lower` via raw SQL; update `PayrollDbContext`, `CompanyEmployeeEntities`, `AppSession`, `AuthRepository`, `AuthorizationModels`, `DatabaseSeeder`, `docs/payroll_schema_v4.sql`, and `DbContextModelTests`, satisfies **AC-1**, **AC-2**, **AC-6**.
2. Update `IEmployeeRepository` / `EmployeeRepository`, `CompanyRepository`, `AttendanceRepository`, `AttendanceImportService`, `AuthenticationService`, `EmployeeValidator`, `EmployeeService`, `CompanyScopeLoader`, `AuthorizationService`, and `CompanyService` to read/write `employee_companies` exclusively, support editable/unique `EmployeeCode`, handle `Withholding Tax` (including profile/payslip views), enforce Supervisor `FOR UPDATE` company merge and `Forbidden` guards, and enforce `FOR UPDATE` last/self Admin checks on company deactivation/deletion, satisfies **AC-1**, **AC-2**, **AC-3**, **AC-4**, **AC-6**, **AC-7**.
3. Update `UserAccountService` and `EmployeeFormValidator` so User Account creation and editing run `EmployeeValidator` (`requireEmail: true`) before Supabase Auth and persist `EmployeeCode`, `BasicSalary`, `Shift`, `DateHired`, `WorkingDays`, all 6 `Statutory Benefits`, and multi company assignments for both `ADMIN` and `SUPERVISOR`, satisfies **AC-1**, **AC-2**, **AC-5**, **AC-8**.
4. Extract shared `EmployeePayrollFieldsControl` and update `AddEmployeeModal`, `ReassignEmployeeCompanyModal`, `UserAccountEditorModal`, `DeleteCompanyConfirmModal`, `EmployeeManagementControl`, and `SystemAdminControl` (plus any remaining `CompanyId` callers) and add unit tests covering all new validations, multi company flows, and authorization rules, satisfies **AC-1**, **AC-2**, **AC-3**, **AC-4**, **AC-5**, **AC-7**, **AC-8**.

## Migration plan

**Strategy**: Single coordinated EF Core migration with idempotent backfill before column removal.
**Phases**:
1. Run `INSERT INTO employee_companies (employee_id, company_id, created_at) SELECT employee_id, company_id, NOW() FROM employees WHERE company_id IS NOT NULL ON CONFLICT DO NOTHING`, plus link any `ADMIN` row with 0 `employee_companies` entries to all active companies.
2. Add `has_withholding_tax` (`boolean DEFAULT false`) and `withholding_tax_amount` (`numeric(15,2) DEFAULT 0`) with `CHECK >= 0` to `employee_benefits`; drop `IX_employees_employee_code`, trim/uppercase `employee_code`, and create `ux_employees_code_lower` on `LOWER(btrim(employee_code))` via raw SQL (preserving SQLite `EnsureCreated()` tests).
3. Drop `ix_employees_company_status`, drop the `employees.company_id` foreign key, and drop `employees.company_id`.
**Rollback**: Restore `employees.company_id` as nullable FK using `DISTINCT ON (employee_id) company_id ORDER BY created_at, company_id` from `employee_companies`, drop `ux_employees_code_lower`, restore `IX_employees_employee_code`, and drop the two withholding tax columns.
**Risks**: Existing duplicate `employee_code` values differing only by case or whitespace will fail index creation unless checked/cleaned first; any query still referencing `EmployeeEntity.CompanyId` will fail to compile, which gives compile time safety across the C# codebase.

## Consequences

**Positive**:
- Single source of truth (`employee_companies`) eliminates sync bugs between `employees.company_id` and `employee_companies`.
- Employees, Supervisors, and Admins share consistent payroll fields, Statutory Benefits (including Withholding Tax), and multi company assignment rules.

**Negative / tradeoffs**:
- Every query and DTO that previously read `EmployeeEntity.CompanyId` or `HomeCompanyId` must be updated to use `EmployeeCompanies`.
- `UserAccountEditorModal` becomes taller and denser, requiring scrollable layout polish to fit payroll and benefit fields cleanly.

**Neutral**:
- Existing `AppHeader` company switcher continues to pick an active company from `AssignedCompanyIds` for Supervisor operational screens.

## Follow-up

- [ ] Enroll this feature in `docs/scope/scope.md` after spec confirmation.
- [ ] Run `/sync` after implementation to document `employee_companies` as the sole company link in `AGENTS.md` / `CLAUDE.md`.
