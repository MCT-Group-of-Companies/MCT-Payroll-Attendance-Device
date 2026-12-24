# Rationale: 0006. Employee form shifts, statutory benefits, and validation

## Context

The Add Employee and Edit Employee modal (`AddEmployeeModal`) currently displays Position, Contact Number, and Employment Type, which are no longer needed by the payroll workflow. At the same time, the form lacks employee Shift (`Morning` or `Night`) and two recurring monthly items under Statutory Benefits (`CashBond` and `Others`).

More importantly, the current implementation has a mismatch between UI, validation, and database storage. `AddEmployeeModal` validates only a few fields inline, returns an in memory `EmployeeRecord`, and relies on fields (`Position`, `EmploymentType`, `Phone`, `WorkingDays`, and benefit amounts) that are not stored in `employees` or `employee_salaries` in PostgreSQL. Without aligning the schema and separating validation, repository, service, and UI layers, invalid data can pass into persistence and database errors cannot be surfaced cleanly inside the modal.

## Options considered

### Option 1: Fix in place with layered code separation and a one to one `employee_benefits` table

Update `AddEmployeeModal` and `EmployeeManagementControl` in place, extract `EmployeeFormValidator` (frontend), `EmployeeValidator` (backend), `IEmployeeRepository` / `EmployeeRepository`, and `EmployeeService`, and store `date_hired`, `shift`, and `working_days` on `employees` alongside a dedicated one to one `employee_benefits` table.

**Pros**:
- Keeps `employees` focused on identity, employment status, and schedule while isolating payroll benefit flags and amounts in `employee_benefits` (matching `employee_salaries`).
- Mirrors the repository, validator, service, and async modal pattern already established in spec 0004 (`CompanyManagement`).
- Avoids maintaining two parallel employee modals during rollout.

**Cons**:
- Requires updating `EmployeeRecord` callers across `EmployeeManagementControl`, `EmployeeDetailsHubModal`, `EmployeeProfilePages`, and `PayslipDocumentService`.
- Requires a new `employee_benefits` table and migration.

### Option 2: Store all new fields directly on `employees`

Add `date_hired`, `shift`, `working_days`, and all 10 benefit columns (`has_*` and `*_amount`) directly onto the `employees` table, while still separating validators and repository.

**Pros**:
- Requires no join when querying `employees` for benefits.
- Slightly simpler migration with one table altered.

**Cons**:
- Mixes payroll deduction configuration with core employee identity and login columns on an already wide `employees` table.
- Diverges from `employee_salaries`, which already uses a dedicated one to one table.

### Option 3: Strangler pattern with a new modal alongside `AddEmployeeModal`

Build a new `EmployeeEditorModal` using the new schema while keeping `AddEmployeeModal` active behind a feature flag until cutover.

**Pros**:
- Allows side by side comparison during development.

**Cons**:
- Unnecessary complexity for a single desktop modal that is not live in production with concurrent web clients; doubles UI maintenance.

## Rationale

Option 1 fits the existing codebase architecture and constraints best. `employee_salaries` already establishes the one to one extension table pattern for payroll figures linked to `employees`, so placing `SSS`, `PhilHealth`, `Pag-IBIG`, `CashBond`, and `Others` in `employee_benefits` keeps `employees` clean while remaining trivial to load via `.Include(e => e.Benefits)`.

Storing `working_days` as a 7 character `0`/`1` string (`CHAR(7)`) instead of a PostgreSQL `boolean[]` array ensures the model works in both Npgsql PostgreSQL and the SQLite test provider used by the project's unit tests, with PostgreSQL specific `CHECK` expressions (`~`, `POSITION`) guarded by provider (`IsNpgsql()`) so SQLite `EnsureCreated()` succeeds. Similarly, mirroring spec 0004's split between `EmployeeFormValidator`, `EmployeeValidator`, `IEmployeeRepository`, and an async modal callback guarantees that both UI input errors and PostgreSQL constraint errors (such as duplicate `employee_email`) appear inline inside `AddEmployeeModal` without losing user input.
