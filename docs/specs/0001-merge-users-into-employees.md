# 0001. Merge users into employees

**Date**: 2026-12-22
**Status**: Proposed

## Summary

This decision merges the separate `users` and `employees` database tables into a single `employees` table and drops `users`, `roles`, `permissions`, and `role_permissions`. Every person who signs into the payroll application (Admins and Supervisors) is also an employee on payroll, while regular employees stay on payroll without login credentials. All foreign keys (database links between tables) that used to point to `users` now point to `employees`, and `user_companies` becomes `employee_companies`. For building, this updates both the PostgreSQL schema file and the Entity Framework Core (EF Core, the C# database layer) models, repositories, seeder, and unit tests together.

## Context

The current database design in `docs/payroll_schema_v3.sql` defines `users` and `employees` as two separate tables with no link between them. `users` stores login credentials and is referenced by seven audit and action columns across payroll, attendance, deductions, adjustments, company access, and audit logs. `employees` stores payroll identity (`company_id`, `employee_code`, `employee_name`, `employee_email`, `department`, `status`) and is referenced by seven payroll and attendance tables.

In the business domain, every person who logs into the desktop application (Admins and Supervisors) is an employee who also receives payroll. Regular staff receive payroll and attendance tracking but do not log into the system. Keeping two unrelated tables duplicates personal data (`full_name` versus `employee_name`, `email` versus `employee_email`, `is_active` versus `status`), creates sync bugs when an employee resigns or changes email, and prevents tying an actor's actions directly to their employee record.

There is also drift between the SQL schema and the C# code. `docs/payroll_schema_v3.sql` still defines `roles`, `permissions`, `role_permissions`, and `users.role_id`, whereas `PayrollDbContext.cs` and `SecurityEntities.cs` on the current branch already simplified authorization to a single `is_admin` boolean on `users`. A single `is_admin` flag cannot distinguish between Admins and Supervisors, while keeping three separate RBAC (role based access control) tables adds complexity the current app does not use.

The application is still in active development with 64 C# source files and localized data layer references (`Data/`, `AppSession.cs`, and `DbContextModelTests.cs`), making now the lowest cost point to align the schema and EF Core model.

## Requirements

**User stories**:
- As an Admin, I want one employee record to hold both payroll details and optional login credentials so I do not maintain duplicate person records across two tables.
- As an Admin or Supervisor, I want to sign in with my username or email only while my employment status is active so terminated or resigned staff automatically lose system access.
- As an Admin, I want multi company management access preserved separately from an employee's home payroll company so an Admin or Supervisor can manage payroll for more than one company.
- As a developer, I want every foreign key in PostgreSQL and EF Core mapped cleanly to `employees` so attendance, payroll, deductions, adjustments, and audit logs remain referentially intact.

**Acceptance criteria**:
- **AC-1**: The PostgreSQL schema and `PayrollDbContext` drop `users`, `user_companies`, `roles`, `permissions`, and `role_permissions`, and keep `employees` as the single person table (20 mapped EF Core entity types total).
- **AC-2**: `employees` adds `role` (`ADMIN`, `SUPERVISOR`, `EMPLOYEE`, default `EMPLOYEE`), nullable `username`, nullable `password_hash`, and nullable `last_login_at`, with a single biconditional `CHECK` constraint (`ck_employees_role_credentials`) requiring `(role = 'EMPLOYEE' AND username IS NULL AND password_hash IS NULL) OR (role IN ('ADMIN','SUPERVISOR') AND username IS NOT NULL AND btrim(username) <> '' AND password_hash IS NOT NULL AND btrim(password_hash) <> '')`.
- **AC-3**: `employees` enforces case insensitive uniqueness on non null `username` (`ux_employees_username` on `LOWER(username) WHERE username IS NOT NULL`) and on non null login emails (`ux_employees_email` on `LOWER(employee_email) WHERE employee_email IS NOT NULL AND role IN ('ADMIN','SUPERVISOR')`), and normalizes blank strings to `NULL` on write so regular staff without login cannot collide.
- **AC-4**: All 16 foreign key relationships (across `employee_companies`, `employee_salaries`, `employee_allowances`, `employee_deductions`, `attendance_files`, `attendance_imports`, `attendance`, `payrolls`, `payroll_details`, `payroll_adjustments`, and `audit_logs`) point to `employees(employee_id)` with `RESTRICT` delete behavior everywhere except `employee_companies.employee_id` (`CASCADE`), keeping existing scalar property names (`CreatedBy`, `ApprovedBy`, `DistributedBy`, `UploadedBy`, `RecordedBy`) and explicit `.WithMany()` wiring so EF Core never creates shadow foreign keys.
- **AC-5**: `audit_logs.user_id` is renamed to `audit_logs.employee_id` (nullable `BIGINT`, `FK` to `employees(employee_id)`), and `user_companies` is renamed to `employee_companies` with composite key `(employee_id, company_id)`.
- **AC-6**: `AuthRepository.AuthenticateAsync` authenticates against `db.Employees` by trimmed, case insensitive `username` or `employee_email`, allowing sign in only when `status == "ACTIVE"`, `role` is `ADMIN` or `SUPERVISOR`, `username` and `password_hash` are present, and the password verifies; on success it updates `last_login_at` and returns `AuthenticatedUser` with `EmployeeId`, `Username`, `FullName`, `Email` (`string?`), `Role`, computed `IsAdmin`, `HomeCompanyId`, and `AssignedCompanyIds`.
- **AC-7**: `DatabaseSeeder.SeedAdminAsync` is idempotent: it matches an existing admin by case insensitive `username`, `employee_email`, or `employee_code` (returning it as is while ensuring its `employee_companies` link exists), or creates a default active company (`companyName = "MCT"`), creates the initial `ADMIN` employee (`employeeCode = "ADMIN-001"`), and links them in `employee_companies`.
- **AC-8**: Automated unit tests in `MCT.PayrollAttendance.Tests` verify the updated 20 entity `PayrollDbContext` model metadata (entity count, foreign key targets, delete behaviors, no shadow FKs, partial unique index filters, and declared `HasCheckConstraint` names) without requiring a live PostgreSQL server, alongside password hashing and auth eligibility checks.

## Options considered

### Option 1: Keep `users` and `employees` separate and add an optional `employee_id` link on `users`

Keep both tables in place, add a nullable unique `employee_id` foreign key on `users`, and keep login and RBAC fields on `users`.

**Pros**:
- Supports non employee system accounts (such as an external IT administrator) without adding dummy payroll rows.
- Requires fewer foreign key changes on existing actor columns (`created_by`, `approved_by`, `recorded_by`).

**Cons**:
- Duplicates name, email, and active status across two tables, creating ongoing sync bugs when an employee leaves or updates contact details.
- Adds join complexity to every screen that manages Admins, Supervisors, and staff together.

### Option 2: Merge into `employees` and drop `users`, `roles`, `permissions`, and `role_permissions`

Keep `employees` as the single person table, add `role` plus nullable login columns (`username`, `password_hash`, `last_login_at`), rename `user_companies` to `employee_companies` and `audit_logs.user_id` to `audit_logs.employee_id`, and remap all actor foreign keys to `employees(employee_id)`.

**Pros**:
- Matches the business reality where 100% of login users are employees on payroll, eliminating duplicate person data and status drift.
- Keeps all seven core payroll and attendance tables unchanged in their `employee_id` links while cleanly distinguishing `ADMIN`, `SUPERVISOR`, and `EMPLOYEE`.

**Cons**:
- Seeding the first Admin requires creating or selecting a company and assigning an `employee_code`.
- If the business later introduces an external account that must never appear on payroll, a future change will be needed (for example a non payroll flag or separate service account).

### Option 3: Merge into `users` and drop `employees`

Keep `users` as the single table and move `company_id`, `employee_code`, `department`, and `status` onto `users`.

**Pros**:
- Keeps existing actor foreign keys (`created_by`, `approved_by`, `recorded_by`) and `user_companies` pointing to `users(user_id)`.

**Cons**:
- Misleading domain naming: most rows in the table are regular staff who can never log in as system users.
- Forces renaming `employee_id` across seven core payroll and attendance tables (`employee_salaries`, `employee_allowances`, `employee_deductions`, `attendance`, `payroll_details`, `payroll_adjustments`, `attendance_imports`).

## Decision

**Chosen option**: Option 2: Merge into `employees` and drop `users`, `roles`, `permissions`, and `role_permissions`

Consolidate all person and login records into `employees` with a constrained `role` column (`ADMIN`, `SUPERVISOR`, `EMPLOYEE`) and nullable login credentials, replace `user_companies` with `employee_companies`, rename `audit_logs.user_id` to `audit_logs.employee_id`, and remap every actor foreign key to `employees(employee_id)`.

## Rationale

Every user who signs into the application (Admins and Supervisors) is also an employee on payroll, while regular employees never log in. Because every row is an employee and only a subset are login users, `employees` is the natural primary entity and avoids renaming the seven payroll and attendance tables that already depend on `employee_id`.

Modeling `role` as a constrained `VARCHAR(50)` column on `employees` resolves the drift between `payroll_schema_v3.sql` and `PayrollDbContext.cs`, directly supports the Admin and Supervisor split, and removes three unused RBAC tables. Keeping `employee_companies` alongside `employees.company_id` preserves the distinction between an employee's single home payroll company and the multiple companies an Admin or Supervisor may manage.

## Feature design

**Data model sketch**:

Dropped tables: `users`, `user_companies`, `roles`, `permissions`, `role_permissions`.

Merged table `employees`:
- `employee_id` (`BIGINT` identity, `PK`)
- `company_id` (`BIGINT`, `NOT NULL`, `FK` to `companies(company_id)`, `RESTRICT`)
- `employee_code` (`VARCHAR(50)`, `NOT NULL`, `UNIQUE`)
- `employee_name` (`VARCHAR(100)`, `NOT NULL`)
- `employee_email` (`VARCHAR(100)`, `NULL`, case insensitive partial `UNIQUE` index `ux_employees_email` on `LOWER(employee_email) WHERE employee_email IS NOT NULL AND role IN ('ADMIN','SUPERVISOR')`)
- `department` (`VARCHAR(50)`, `NULL`)
- `status` (`VARCHAR(50)`, `NOT NULL`, default `'ACTIVE'`, `CHECK (status IN ('ACTIVE','INACTIVE','RESIGNED','TERMINATED'))`)
- `role` (`VARCHAR(50)`, `NOT NULL`, default `'EMPLOYEE'`, `CHECK (role IN ('ADMIN','SUPERVISOR','EMPLOYEE'))`)
- `username` (`VARCHAR(50)`, `NULL`, case insensitive partial `UNIQUE` index `ux_employees_username` on `LOWER(username) WHERE username IS NOT NULL`)
- `password_hash` (`VARCHAR(255)`, `NULL`)
- `last_login_at` (`TIMESTAMPTZ`, `NULL`)
- `created_at` (`TIMESTAMPTZ`, `NOT NULL`, default `now()`)
- `updated_at` (`TIMESTAMPTZ`, `NOT NULL`, default `now()`)
- Indexes: `ix_employees_company_status (company_id, status)`, `ux_employees_username (LOWER(username)) WHERE username IS NOT NULL`, `ux_employees_email (LOWER(employee_email)) WHERE employee_email IS NOT NULL AND role IN ('ADMIN','SUPERVISOR')`
- Table `CHECK` constraint `ck_employees_role_credentials`: `(role = 'EMPLOYEE' AND username IS NULL AND password_hash IS NULL) OR (role IN ('ADMIN','SUPERVISOR') AND username IS NOT NULL AND btrim(username) <> '' AND password_hash IS NOT NULL AND btrim(password_hash) <> '')` (also declared in `PayrollDbContext` via `HasCheckConstraint`)

Join table `employee_companies` (replaces `user_companies`):
- `employee_id` (`BIGINT`, `NOT NULL`, `PK`, `FK` to `employees(employee_id)`, `ON DELETE CASCADE`)
- `company_id` (`BIGINT`, `NOT NULL`, `PK`, `FK` to `companies(company_id)`, `RESTRICT`)
- `created_at` (`TIMESTAMPTZ`, `NOT NULL`, default `now()`)

Complete foreign key map pointing to `employees(employee_id)`:
| Table | Column | Nullability | Cardinality | Delete behavior | EF Core navigation |
|---|---|---|---|---|---|
| `employee_companies` | `employee_id` | `NOT NULL` | `N:M` with `companies` | `CASCADE` | `EmployeeCompanyEntity.Employee` |
| `employee_salaries` | `employee_id` | `NOT NULL` | `1:1` | `RESTRICT` | `EmployeeSalaryEntity.Employee` |
| `employee_allowances` | `employee_id` | `NOT NULL` | `1:N` | `RESTRICT` | `EmployeeAllowanceEntity.Employee` |
| `employee_deductions` | `employee_id` | `NOT NULL` | `1:N` | `RESTRICT` | `EmployeeDeductionEntity.Employee` |
| `employee_deductions` | `created_by` | `NOT NULL` | `N:1` | `RESTRICT` | `EmployeeDeductionEntity.CreatedByEmployee` |
| `attendance_files` | `uploaded_by` | `NOT NULL` | `N:1` | `RESTRICT` | `AttendanceFileEntity.UploadedByEmployee` |
| `attendance_imports` | `matched_employee_id` | `NULL` | `N:1` | `RESTRICT` | `AttendanceImportEntity.MatchedEmployee` |
| `attendance` | `employee_id` | `NOT NULL` | `1:N` | `RESTRICT` | `AttendanceEntity.Employee` |
| `attendance` | `recorded_by` | `NOT NULL` | `N:1` | `RESTRICT` | `AttendanceEntity.RecordedByEmployee` |
| `payrolls` | `created_by` | `NOT NULL` | `N:1` | `RESTRICT` | `PayrollEntity.CreatedByEmployee` |
| `payrolls` | `approved_by` | `NULL` | `N:1` | `RESTRICT` | `PayrollEntity.ApprovedByEmployee` |
| `payrolls` | `distributed_by` | `NULL` | `N:1` | `RESTRICT` | `PayrollEntity.DistributedByEmployee` |
| `payroll_details` | `employee_id` | `NOT NULL` | `1:N` | `RESTRICT` | `PayrollDetailEntity.Employee` |
| `payroll_adjustments` | `employee_id` | `NOT NULL` | `1:N` | `RESTRICT` | `PayrollAdjustmentEntity.Employee` |
| `payroll_adjustments` | `created_by` | `NOT NULL` | `N:1` | `RESTRICT` | `PayrollAdjustmentEntity.CreatedByEmployee` |
| `audit_logs` | `employee_id` | `NULL` | `N:1` | `RESTRICT` | `AuditLogEntity.Employee` (index `ix_audit_logs_employee (employee_id, created_at)`) |

**Interface surface** (C# data layer and session contracts):
| Component / Method | Key inputs | Key outputs | Auth / Scope | Key failure cases |
|---|---|---|---|---|
| `AuthRepository.AuthenticateAsync` | `emailOrUsername: string`, `password: string` | `AuthenticatedUser?` (`EmployeeId`, `Username`, `FullName`, `Email: string?`, `Role`, computed `IsAdmin`, `HomeCompanyId`, `AssignedCompanyIds`) | Public login call | Returns `null` if blank input, employee not found (trimmed, case insensitive match on `username` or `employee_email` scoped to `ADMIN`/`SUPERVISOR`), `status != "ACTIVE"`, credentials null, or bad password |
| `DatabaseSeeder.SeedAdminAsync` | `username`, `fullName`, `email`, `password`, optional `companyName = "MCT"`, optional `employeeCode = "ADMIN-001"` | `EmployeeEntity` | Startup / CLI seed | Idempotent: matches existing row by case insensitive `username`, `employee_email`, or `employee_code`; returns existing row as is and ensures `employee_companies` link exists without duplicating |
| `AppSession` | `AuthenticatedUser?` | `CurrentUser` (`EmployeeId`, `Role`, `IsAdmin`, `HomeCompanyId`, `AssignedCompanyIds`) | In process desktop session | `null` when signed out |
| `EmployeeRepository` | `EmployeeRecord` | `IReadOnlyList<EmployeeRecord>`, `EmployeeRecord?` | Authenticated Admin / Supervisor | Normalizes blank email to `NULL`; inserts default `role = "EMPLOYEE"` and `NULL` credentials; updates preserve existing login columns; projects to `EmployeeRecord` without exposing `password_hash` |

**Value sourcing**:
| Action | Value produced / displayed | Source |
|---|---|---|
| `AuthenticateAsync` | `AuthenticatedUser.EmployeeId` | `employees.employee_id` |
| `AuthenticateAsync` | `AuthenticatedUser.Username` | `employees.username` (guaranteed non null for `ADMIN` and `SUPERVISOR`) |
| `AuthenticateAsync` | `AuthenticatedUser.FullName` | `employees.employee_name` |
| `AuthenticateAsync` | `AuthenticatedUser.Email` | `employees.employee_email` (`string?`, preserved as `null` when unset) |
| `AuthenticateAsync` | `AuthenticatedUser.Role` | `employees.role` (`"ADMIN"` or `"SUPERVISOR"`) |
| `AuthenticateAsync` | `AuthenticatedUser.IsAdmin` | Derived from `Role == "ADMIN"` |
| `AuthenticateAsync` | `AuthenticatedUser.HomeCompanyId` | `employees.company_id` |
| `AuthenticateAsync` | `AuthenticatedUser.AssignedCompanyIds` | `employee_companies.company_id` rows for `employees.employee_id` |
| `AuthenticateAsync` | `employees.last_login_at` | `DateTimeOffset.UtcNow` written on successful sign in (`updated_at` left to DB trigger) |
| `SeedAdminAsync` | Existing admin match | Case insensitive lookup on `employees.username`, `employees.employee_email`, or `employees.employee_code` |
| `SeedAdminAsync` | `companies.company_id` for initial admin | Existing company matching `companyName` (case insensitive), or newly inserted company (`company_name = companyName`, `is_active = true`, default `"MCT"`) |
| `SeedAdminAsync` | `employees.employee_code` | `employeeCode` input (default `"ADMIN-001"`) |
| `SeedAdminAsync` | `employee_companies` assignment | Composite of seeded `employee_id` and seeded `company_id` |
| `EmployeeRepository.UpsertAsync` | New employee `role`, `username`, `password_hash`, `last_login_at` | Defaults to `role = "EMPLOYEE"` and `NULL` credentials on insert; untouched on update |
| `EmployeeRepository.GetAllAsync` / `GetByCodeAsync` | `EmployeeRecord` projection | Explicit DTO mapping excluding `password_hash`, `username`, and `last_login_at` |

**Key invariants**:
- Single biconditional `CHECK` constraint `ck_employees_role_credentials`: `(role = 'EMPLOYEE' AND username IS NULL AND password_hash IS NULL) OR (role IN ('ADMIN','SUPERVISOR') AND username IS NOT NULL AND btrim(username) <> '' AND password_hash IS NOT NULL AND btrim(password_hash) <> '')`.
- Demoting an `ADMIN` or `SUPERVISOR` to `EMPLOYEE` must clear `username` and `password_hash` to `NULL` so no stale credentials or reserved usernames remain.
- Only rows with `status = 'ACTIVE'` and `role IN ('ADMIN', 'SUPERVISOR')` may authenticate.
- Non null `username` is globally case insensitively unique; non null `employee_email` is case insensitively unique among `ADMIN` and `SUPERVISOR` rows. Blank strings are normalized to `NULL` before save.
- `EmployeeRepository.UpsertAsync` inserts `role = "EMPLOYEE"` with `NULL` credentials, preserves login columns on update, and never exposes `password_hash` in `EmployeeRecord`.
- Actor foreign keys keep their scalar property names (`CreatedBy`, `ApprovedBy`, `DistributedBy`, `UploadedBy`, `RecordedBy`) and configure `.WithMany()` explicitly in `PayrollDbContext` so EF Core creates zero shadow foreign keys.
- `audit_logs` remains append only (`trg_audit_logs_immutable` unchanged), with `employee_id` referencing `employees(employee_id)`.
- Every table in `PayrollDbContext` keeps `DeleteBehavior.Restrict` by default, with explicit `Cascade` only on `employee_companies.employee_id` and `attendance_imports.attendance_file_id`, and `SetNull` on `attendance.import_id`.

**Security model**:
- `ADMIN`: can sign in when `status = 'ACTIVE'`, has full access across their assigned companies in `employee_companies` plus system and admin configuration.
- `SUPERVISOR`: can sign in when `status = 'ACTIVE'`, scoped to their assigned companies in `employee_companies` for day to day attendance and payroll operations (excluding admin only configuration).
- `EMPLOYEE`: cannot sign in; represented strictly as a payroll and attendance subject.
- Employment termination or deactivation (`status` set to `INACTIVE`, `RESIGNED`, or `TERMINATED`) immediately blocks sign in without deleting historical payroll or audit records.
- Passwords continue to use PBKDF2 with SHA 256 (`100,000` iterations, 16 byte random salt) via `AuthRepository.HashPassword`.

**Critical test scenarios**:
- Happy path: `PayrollDbContext` builds 20 entity types, maps `employees` with `role`, `username`, `password_hash`, `last_login_at`, maps `employee_companies`, maps `audit_logs.employee_id`, and points all actor foreign keys to `employees(employee_id)`, verifies **AC-1**, **AC-4**, **AC-5**, **AC-8**.
- Happy path: `AuthenticateAsync` succeeds for an `ACTIVE` `ADMIN` or `SUPERVISOR` by `username` or `employee_email` and updates `last_login_at`, verifies **AC-6**.
- Auth denial: `AuthenticateAsync` returns `null` for `role = 'EMPLOYEE'`, for an `INACTIVE` / `RESIGNED` / `TERMINATED` `ADMIN` or `SUPERVISOR`, or for a wrong password, verifies **AC-6**.
- Constraint integrity: PostgreSQL rejects an `ADMIN` or `SUPERVISOR` row missing `username` or `password_hash`, rejects a row with only one of `username` or `password_hash`, and rejects duplicate non null `username` or `employee_email`, verifies **AC-2**, **AC-3**.
- Seeder idempotency: calling `SeedAdminAsync` twice creates one default company, one `ADMIN` employee, and one `employee_companies` link without error, verifies **AC-7**.

## Build plan

No project build approach is recorded in `AGENTS.md` or `docs/scope/`, so this plan uses end to end vertical slices (schema first, then EF Core model, then auth and seeding, then test verification).

1. Create `docs/payroll_schema_v4.sql` (keeping `docs/payroll_schema_v3.sql` intact for rollback) removing `roles`, `permissions`, `role_permissions`, `users`, and `user_companies`, adding `role`, `username`, `password_hash`, `last_login_at`, `ck_employees_role_credentials`, and case insensitive partial unique indexes to `employees`, adding `employee_companies`, renaming `audit_logs.user_id` to `employee_id`, and remapping all actor foreign keys to `employees(employee_id)`; also add the optional single transaction upgrade script `docs/migrations/v3_to_v4_merge_users_into_employees.sql`, satisfies **AC-1**, **AC-2**, **AC-3**, **AC-4**, **AC-5**.
2. Refactor EF Core entities (`CompanyEmployeeEntities.cs`, `PayrollEntities.cs`, `AttendanceEntities.cs`, `DeductionAllowanceEntities.cs`, `AuditLogEntity.cs`), remove `SecurityEntities.cs` (`UserEntity`), add `EmployeeCompanyEntity` and login properties on `EmployeeEntity`, keep existing actor scalar FK property names (`CreatedBy`, `ApprovedBy`, `DistributedBy`, `UploadedBy`, `RecordedBy`), and rename actor navigations (`*User` to `*Employee`), satisfies **AC-1**, **AC-2**, **AC-4**, **AC-5**.
3. Update `PayrollDbContext.cs` to remove `Users` and `UserCompanies`, add `EmployeeCompanies`, declare `ck_employees_role_credentials` via `HasCheckConstraint`, configure the case insensitive partial unique indexes on `employees`, configure `employee_companies` cascade delete, and wire all actor foreign keys with explicit `.WithMany()` to `employees(employee_id)` without shadow FKs, satisfies **AC-1**, **AC-2**, **AC-3**, **AC-4**, **AC-5**.
4. Update `AuthRepository.cs`, `AppSession.cs`, `DatabaseSeeder.cs`, `EmployeeRepository.cs`, and any UI callers of `AppSession.CurrentUser` so authentication queries `db.Employees` case insensitively with `ACTIVE` plus `ADMIN` or `SUPERVISOR` checks, `AuthenticatedUser` exposes `EmployeeId`, `Role`, `HomeCompanyId`, and `AssignedCompanyIds`, `SeedAdminAsync` idempotently seeds the default company, initial `ADMIN` employee, and `employee_companies` link, and `EmployeeRepository.UpsertAsync` normalizes blank emails to `NULL` while preserving login columns, satisfies **AC-6**, **AC-7**.
5. Update `tests/MCT.PayrollAttendance.Tests/DbContextModelTests.cs` (and add auth and seeder unit tests) to assert the 20 entity model metadata, FK targets, zero shadow FKs, declared check constraint names, partial unique index filters, login eligibility checks, and idempotent admin seeding without requiring a live PostgreSQL instance, satisfies **AC-8**.

## Migration plan

**Strategy**: big bang recreate for fresh development databases, with an optional in place SQL upgrade script for existing development databases.

**Phases**:
1. **Fresh development database (default path)**: drop and recreate the dev database, then execute `docs/payroll_schema_v4.sql` and run `DatabaseSeeder.SeedAdminAsync`.
2. **Existing development database (optional upgrade script `docs/migrations/v3_to_v4_merge_users_into_employees.sql`, single transaction)**:
   - Add `role` (default `'EMPLOYEE'`), `username`, `password_hash`, and `last_login_at` to `employees`, and create `employee_companies`.
   - Build a temporary mapping table `(old_user_id BIGINT PRIMARY KEY, new_employee_id BIGINT NOT NULL)` so integer IDs never collide between `users` and `employees`.
   - For each row in `users`, match an existing `employees` row by case insensitive email (when unique) or insert a new `employees` row under the default company (mapping `is_active = false` to `status = 'INACTIVE'`, `is_admin = true` to `role = 'ADMIN'`, else `'SUPERVISOR'`, and generating a unique `employee_code` such as `'USR-' || user_id`), recording the pair in the mapping table.
   - Copy `user_companies` into `employee_companies` using the mapping table.
   - Drop old actor FK constraints, rewrite actor IDs via the mapping table on `employee_deductions.created_by`, `attendance_files.uploaded_by`, `attendance.recorded_by`, `payrolls.created_by` / `approved_by` / `distributed_by`, `payroll_adjustments.created_by`, and rename `audit_logs.user_id` to `employee_id` (temporarily disabling and re enabling `trg_audit_logs_immutable` inside the same transaction), then add the new FK constraints pointing to `employees(employee_id)`.
   - Add `ux_employees_username`, `ux_employees_email`, and `ck_employees_role_credentials`, and drop `user_companies`, `users`, `role_permissions`, `permissions`, and `roles`.

**Rollback**:
- Revert the single code commit and re run `docs/payroll_schema_v3.sql` (or restore the pre migration `pg_dump` backup for an upgraded dev database).

**Risks**:
- Rewriting `audit_logs.user_id` on an existing database will be blocked by `trg_audit_logs_immutable` unless the migration runs on a fresh database or temporarily disables that trigger inside a controlled maintenance transaction.
- Existing `employees` rows with duplicate non null `employee_email` values will fail creation of `ux_employees_email` until duplicates are cleaned up.

## Consequences

**Positive**:
- Single source of truth for people: name, email, and employment status are stored once and never drift between login and payroll.
- Deactivating, resigning, or terminating an employee automatically revokes application login.
- Schema SQL and EF Core `PayrollDbContext` are back in 1 to 1 alignment, supporting both `ADMIN` and `SUPERVISOR` roles without three unused RBAC tables.

**Negative / tradeoffs**:
- Every login account must belong to a company and carry an `employee_code`, so initial seeding must create or select a default company first.
- Adding a future external system user who is not on payroll (for example a third party auditor or automated service account) would require a later schema extension.

**Neutral**:
- Actor foreign keys keep their action names (`created_by`, `approved_by`, `distributed_by`, `uploaded_by`, `recorded_by`) while pointing to `employees(employee_id)`; `audit_logs` uses `employee_id`.
- `DbContextModelTests` entity count changes from 21 to 20.

## Follow-up

- [ ] Define screen level authorization rules for `ADMIN` versus `SUPERVISOR` (which WinForms menus and payroll actions each role can perform) in a dedicated spec when building role based UI restrictions.
- [ ] Run `/audit` to bootstrap root `AGENTS.md` so the C# WinForms, EF Core, and PostgreSQL schema conventions are documented for future specs and builds.
