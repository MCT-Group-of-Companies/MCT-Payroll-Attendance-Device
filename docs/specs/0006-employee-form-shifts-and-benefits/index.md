# 0006. Employee form shifts, statutory benefits, and validation

**Date**: 2026-12-24
**Status**: In Progress

## Summary

This decision updates the Add Employee and Edit Employee modal to remove Position, Contact Number, and Employment Type, add a single Shift choice (Morning or Night), and add CashBond and Others fields inside Statutory Benefits. It aligns the PostgreSQL database and Entity Framework Core (EF Core, the C# database layer) models so every form field is stored in real database columns instead of in memory defaults. It also separates UI rendering, frontend form validation, backend domain validation, database queries, and service business rules into dedicated classes matching the pattern used for company management.

## Requirements

**User stories**:
- As an Admin or Supervisor, I want the Add and Edit Employee form to show only the fields our payroll process uses (removing Position, Contact Number, and Employment Type, and adding Shift, CashBond, and Others) so data entry is fast and accurate.
- As an Admin or Supervisor, I want clear inline validation on every field before and during saving so invalid inputs or duplicate emails never close the modal or corrupt employee records.
- As a developer, I want UI code, frontend validation, backend validation, repository queries, and service transactions separated into focused classes with a matching PostgreSQL schema so changes are easy to test and maintain.

**Acceptance criteria**:
- **AC-1**: `AddEmployeeModal` (used for both Add Employee and Edit Employee) removes the Position, Contact Number, and Employment Type inputs, adds a required Shift selector (`Morning` or `Night`, defaulting to `Morning` in Add mode), and displays 5 Statutory Benefits items (`SSS`, `PhilHealth`, `Pag-IBIG`, `CashBond`, `Others`), each with an enable checkbox (unchecked by default in Add mode) and a Monthly Amount (PHP) numeric input (`0.00` by default, with no automatic salary percentage overwrite). Add mode sets `Status` to `Active` (`Active` and `Inactive` options), `DateHired` to local today, and `WorkingDays` to Monday through Friday (`0111110`, index `0` Sunday through `6` Saturday); Edit mode also allows `Resigned` and `Terminated` statuses.
- **AC-2**: Unchecking any Statutory Benefits checkbox disables its Monthly Amount (PHP) input in the UI and persists `has_<benefit> = false` with `0.00` as the stored amount in PostgreSQL.
- **AC-3**: `EmployeeManagementControl` removes Position, Contact Number, and Employment Type from its table columns and filter controls, displays `Employee ID`, `Full Name`, `Company`, `Shift`, `Status`, `Basic Salary`, `Date Hired`, and `Actions` with a `Shift` filter dropdown (`All Shifts`, `Morning`, `Night`), and uses `DateHired` for recent hire stats and CSV export.
- **AC-4**: Frontend validation (`EmployeeFormValidator`) validates all raw form inputs before any database call: Full Name is required (2 to 100 characters, no control characters), Email Address is optional for regular staff and uses `AuthInputValidator.ValidateEmail` (up to 100 characters) when provided, Company and Status are required, Shift is required (`Morning` or `Night`), Basic Salary (PHP) is a valid decimal greater than `0` (rounded to 2 decimal places with `MidpointRounding.AwayFromZero`), Date Hired (`DateOnly`) is not after local today, at least 1 Working Day (Sunday through Saturday) is selected, and every checked Statutory Benefit has a valid decimal amount greater than or equal to `0`.
- **AC-5**: Backend validation (`EmployeeValidator`) enforces the same domain rules, trims and normalizes non blank emails to lowercase (`NULL` when blank), rejects control characters, validates enum values (`SHIFT` in `MORNING`/`NIGHT`, `STATUS` in `ACTIVE`/`INACTIVE`/`RESIGNED`/`TERMINATED`), validates `BasicSalary > 0` in application logic, and verifies `working_days` is a 7 character string of `0` and `1` with at least one `1`.
- **AC-6**: `AddEmployeeModal` uses an async save callback that blocks `Cancel`, `Esc`, and `FormClosing` (busy state) while calling `EmployeeService.CreateAsync` or `EmployeeService.UpdateAsync`, closes with `DialogResult.Abort` on `SessionInvalidated`, `CompanyRevoked`, or `Forbidden`, keeps the modal open with an inline error banner if validation or PostgreSQL persistence fails (including `23505` duplicate email or code and `23514` check violations), and closes with `DialogResult.OK` only after persistence succeeds.
- **AC-7**: PostgreSQL (`employees` and `employee_benefits`), EF Core entities, `PayrollDbContext`, `IEmployeeRepository` / `EmployeeRepository`, `EmployeeRecord`, `UserAccountService`, and `EmployeeService` store and load `date_hired` (`DateOnly`, `DEFAULT CURRENT_DATE`), `shift`, `working_days`, and all 5 benefit flags and amounts (`has_sss`, `sss_amount`, `has_philhealth`, `philhealth_amount`, `has_pagibig`, `pagibig_amount`, `has_cash_bond`, `cash_bond_amount`, `has_others`, `others_amount`), supersede hardcoded `0.045`/`0.025`/`200` benefit defaults on Profile and Payslip views, generate `EmployeeCode` via `MAX` suffix for `EMP-YYYY-` in `IEmployeeRepository`, and enforce case insensitive uniqueness on non null `employee_email` across all employees (`ux_employees_email_all` created via raw SQL migration).
- **AC-8**: Authorization follows spec 0003: `EmployeeService.ListAsync` filters to regular `Role == "EMPLOYEE"` rows; Admins can create, edit, and reassign employees across any active company; Supervisors can create and edit only regular `EMPLOYEE` records in their currently active assigned company with the Company dropdown locked.

## Decision

**Chosen option**: Option 1: Fix in place with layered code separation and a one to one `employee_benefits` table.

Update `AddEmployeeModal` and `EmployeeManagementControl` in place, separate validation and data access into `EmployeeFormValidator`, `EmployeeValidator`, `IEmployeeRepository` / `EmployeeRepository`, and `EmployeeService`, and add `date_hired`, `shift`, `working_days` on `employees` plus a dedicated `employee_benefits` table in PostgreSQL.

**Implementation skills**: `mct-design-engineer` (`.agents/skills/mct-design-engineer/`) · `supabase-postgres-best-practices` (`C:/Users/User/.gemini/config/skills/supabase-postgres-best-practices/`)

## Feature design

**Data model sketch**:

| Entity | Key fields | Types and nullability | Constraints and relationships |
|---|---|---|---|
| `employees` (existing, extended) | `employee_id` (PK), `company_id` (FK), `employee_code`, `employee_name`, `employee_email`, `status`, `role`, `date_hired`, `shift`, `working_days` | `date_hired DATE NOT NULL DEFAULT CURRENT_DATE`, `shift VARCHAR(20) NOT NULL DEFAULT 'MORNING'`, `working_days CHAR(7) NOT NULL DEFAULT '0111110'` | PostgreSQL `CHECK` on `shift` and `working_days` (guarded for Npgsql so SQLite `EnsureCreated()` succeeds), raw SQL functional unique index `ux_employees_email_all` on `LOWER(employee_email) WHERE employee_email IS NOT NULL` |
| `employee_salaries` (existing) | `salary_info_id` (PK), `employee_id` (FK, unique), `salary_type`, `basic_salary` | `numeric(15,2) NOT NULL` | One to one with `employees` (`ON DELETE CASCADE`), `CHECK (basic_salary >= 0)` in DB and `> 0` in app validators (`SalaryType` defaults to `'MONTHLY'` and preserves existing value on edit) |
| `employee_benefits` (new) | `benefit_id` (PK), `employee_id` (FK, unique), `has_sss`, `sss_amount`, `has_philhealth`, `philhealth_amount`, `has_pagibig`, `pagibig_amount`, `has_cash_bond`, `cash_bond_amount`, `has_others`, `others_amount`, `created_at`, `updated_at` | `BOOLEAN NOT NULL DEFAULT false` for each `has_*`, `NUMERIC(15,2) NOT NULL DEFAULT 0` for each `*_amount`, `TIMESTAMPTZ NOT NULL` | One to one with `employees` (`ON DELETE CASCADE`), `CHECK` on each amount `>= 0`; unchecked zeroing (`has_* = false` implies `0.00m`) enforced in `EmployeeValidator` and `EmployeeService` |

Note on `employees`: `department` was already dropped in migration `20261223134500_DropEmployeeDepartment` and is synced out of `docs/payroll_schema_v4.sql`; `Position`, `Contact Number`, and `Employment Type` are removed from `EmployeeRecord`, service requests, and table UI.

**Service and UI surface**:

| Layer / Class | Responsibility | Key inputs | Key outputs / errors |
|---|---|---|---|
| `Forms/Validation/EmployeeFormValidator.cs` | Frontend raw input validation | Raw text, selected dropdown values, `DateTimePicker` value, `bool[7]` working days, 5 checkbox + amount pairs | `EmployeeFormValidationResult` (field errors and parsed `EmployeeFormInput`) |
| `Forms/Modals/AddEmployeeModal.cs` | Presentation, busy state, inline error banner | Optional `EmployeeRecord`, company list, `lockCompany`, async `Func<EmployeeFormInput, Task<ServiceResult<EmployeeDto>>>` | Calls `EmployeeFormValidator`, invokes async save callback, displays errors inline without closing |
| `Services/Employees/EmployeeValidator.cs` | Backend domain validation and normalization | `CreateEmployeeRequest` or `UpdateEmployeeRequest` | `ValidationResult` (normalized email/name/shift/working days, or `ValidationError` message) |
| `Data/Repositories/EmployeeRepository.cs` (`IEmployeeRepository`) | EF Core queries and persistence | Employee ID, company ID, email check, entity graph (`EmployeeEntity`, `EmployeeSalaryEntity`, `EmployeeBenefitsEntity`) | `EmployeeEntity` / `EmployeeDto` projections, `ExistsByEmailAsync` |
| `Services/Employees/EmployeeService.cs` | Authorization, duplicate email check, transaction, `audit_logs` | `sessionToken`, `CreateEmployeeRequest` / `UpdateEmployeeRequest` | `ServiceResult<EmployeeDto>` (`ValidationError`, `Conflict`, `Forbidden`, `NotFound`) |

**Value sourcing**:

| Action | Value produced / displayed | Source |
|---|---|---|
| Open Edit Employee modal | `FullName`, `Email`, `Company`, `Status`, `DateHired`, `Shift`, `WorkingDays` | Loaded from `employees` columns via `IEmployeeRepository` |
| Open Edit Employee modal | `BasicSalary` | Loaded from `employee_salaries.basic_salary` |
| Open Edit Employee modal | 5 Statutory Benefits checkboxes and amounts | Loaded from `employee_benefits` (`has_*` and `*_amount`) |
| Create Employee | `EmployeeCode` | Auto generated next `EMP-YYYY-NNN` sequence from `IEmployeeRepository` |
| Create / Edit Employee | Unchecked benefit amount | Forced to `0.00m` by `EmployeeValidator` when `has_<benefit>` is `false` |
| Save Employee | `audit_logs` actor and company scope | Resolved from active session in `AuthorizationService` |

**Key invariants**:
- Every employee row has a valid `shift` (`MORNING` or `NIGHT`), a `date_hired` not in the future, and a 7 character `working_days` string containing at least one `1`.
- Whenever `has_<benefit>` is `false`, its paired `*_amount` is saved as `0.00m`.
- Non null `employee_email` values are unique across all rows in `employees` regardless of role or status.
- Neither `AddEmployeeModal` nor `EmployeeManagementControl` queries `PayrollDbContext` directly; all persistence goes through `EmployeeService` and `IEmployeeRepository`.

**Security model**:
- `AuthorizationService` enforces session validity and role rules on every read and write in `EmployeeService`.
- Admins may create, edit, and reassign any employee across active companies.
- Supervisors may create and edit only regular `EMPLOYEE` records inside their active assigned company (`Company` dropdown locked in UI and validated in backend).

**Critical test scenarios**:
- Happy path: Admin creates an employee with Night shift, Monday to Friday working days, `SSS = 1125`, `CashBond = 500`, and `Others = 250`; reloads from database and verifies all fields match, verifies **AC-1**, **AC-6**, **AC-7**.
- Unchecked benefit reset: User unchecks `PhilHealth` (previously `625`) and saves; verifies UI disables input and database stores `has_philhealth = false` and `philhealth_amount = 0.00`, verifies **AC-2**.
- Frontend and backend validation: Blank Full Name, invalid email, `BasicSalary <= 0`, future `DateHired`, zero selected working days, or negative `CashBond` fails in `EmployeeFormValidator` and in `EmployeeValidator`, verifies **AC-4**, **AC-5**.
- Duplicate email handling: Creating or editing an employee with an email already used by another employee returns `Conflict` from `EmployeeService` and displays the inline error banner inside `AddEmployeeModal` without closing, verifies **AC-6**, **AC-7**.
- Role scoping: Supervisor attempting to save an employee for an unassigned company is denied by `EmployeeService`, verifies **AC-8**.

## Migration plan

**Strategy**: Safe phased schema migration (nullable or defaulted additions first, backfill existing rows, then constraints and unique index).
**Phases**:
1. Add `date_hired` (nullable temporarily), `shift` (default `'MORNING'`), and `working_days` (default `'0111110'`) to `employees`, and create `employee_benefits` (`ON DELETE CASCADE`).
2. Backfill `date_hired` on existing `employees` rows from `created_at::date` (or current date if null), insert default `employee_benefits` rows for existing employees, and set `date_hired NOT NULL`.
3. Add `CHECK` constraints (`shift`, `working_days`, non negative benefit amounts) and replace `ux_employees_email` with `ux_employees_email_all` (after checking for any existing duplicate emails on regular employees).
**Rollback**: Drop `employee_benefits`, drop the new columns and constraints on `employees`, and restore the previous `ux_employees_email` partial index.
**Risks**: Existing regular employees in PostgreSQL might share a duplicate non null `employee_email`; the migration or pre check must report or clear duplicates before creating `ux_employees_email_all`.

## Build plan

1. [x] Create the EF Core migration and update `docs/payroll_schema_v4.sql`, `EmployeeEntity`, `EmployeeBenefitsEntity`, `PayrollDbContext` (guarding Npgsql `CHECK` SQL and creating `ux_employees_email_all` via raw SQL), `UserAccountService` (populating `DateHired` and updating email duplicate pre-checks for `ux_employees_email_all`), `DatabaseSeeder`, and `DbContextModelTests` (`21` to `22` entities, `17` to `18` employee FKs, `ux_employees_email_all`), satisfies **AC-2**, **AC-7**.
2. [x] Extract `IEmployeeRepository` (with `GetNextEmployeeCodeAsync` using `MAX` suffix for `EMP-YYYY-`), wire it in `AppServices.InitializeDefaults()`, and update `EmployeeRepository` and `EmployeeRecord` / `EmployeeDto` to map all new fields (defaulting missing `employee_benefits` rows to `false` / `0.00m` on read) and remove `Position`, `Phone`, and `EmploymentType`, satisfies **AC-1**, **AC-3**, **AC-7**.
3. [x] Implement `EmployeeValidator` (using `AuthInputValidator.ValidateEmail`, trimmed lowercase normalization, `DateOnly` local today check, 2 decimal place rounding, and benefit zeroing) and update `EmployeeService` (`ListAsync` filtered to `Role == "EMPLOYEE"`, `CreateAsync`, `UpdateAsync` with benefit upsert, `ReassignCompanyAsync` preserving schedule/benefits, `GetProfileAsync` using `employee_benefits`, `23505`/`23514` handling, and `AuthorizationService` enforcement), satisfies **AC-2**, **AC-5**, **AC-7**, **AC-8**.
4. [x] Implement `EmployeeFormValidator` in `Forms/Validation/` and refactor `AddEmployeeModal` to remove old fields, add Shift (`Morning`/`Night`), CashBond, and Others, wire disabled checkbox inputs, busy state blocking `Cancel`/`Esc`/`FormClosing`, inline error banner, `DialogResult.Abort` on session/auth failures, and async save callback, satisfies **AC-1**, **AC-2**, **AC-4**, **AC-6**.
5. [x] Update `EmployeeManagementControl` (columns, `Shift` filter, `DateHired` stats/CSV export, modal wiring) and remaining callers (`CompanyScopeLoader`, `DashboardControl`, `DeductionsControl`, `PayrollProcessingControl`, `PayslipManagementControl`, `EditPayrollModal`, `EmployeeAttendanceModal`, `ManageDeductionModal`, `AttendanceCsvImportService`, `MainForm`, `PayslipDocumentService`, `EmployeeDetailsHubModal`, `EmployeeProfilePages`), and add unit tests covering frontend validation, backend validation, service rules, and persistence, satisfies **AC-3**, **AC-4**, **AC-5**, **AC-6**, **AC-7**, **AC-8**.

## Consequences

**Positive**:
- Form inputs, domain models, and PostgreSQL tables match one to one with no silent in memory defaults.
- Frontend and backend validators prevent invalid data both immediately in the modal and at the service boundary.
- Clean separation across modal, validator, service, and repository makes unit testing straightforward.

**Negative / tradeoffs**:
- Removing `Position`, `Contact Number`, and `Employment Type` from `EmployeeRecord` requires updating callers across `EmployeeManagementControl`, `EmployeeDetailsHubModal`, `EmployeeProfilePages`, and `PayslipDocumentService`.
- Enforcing unique non null `employee_email` across all employees requires ensuring no legacy duplicate emails exist before applying the unique index.

**Neutral**:
- Existing `employee_deductions` remains for ad hoc or scheduled deductions separate from the 5 monthly Statutory Benefits fields on the employee profile.

## Follow-up

- [ ] Root `AGENTS.md` is missing in this repository; add project wide conventions and pointers to `mct-design-engineer` and `supabase-postgres-best-practices` so future `/develop` and `/architect` runs load them automatically.
- [ ] Verify during the migration whether any existing `employees` rows in PostgreSQL have duplicate non null `employee_email` values before creating `ux_employees_email_all`.

## Rationale

Reasoning and options: see [rationale.md](rationale.md).
