# Verify: merge users into employees · spec 0001 · updated 2026-12-22
_Steps derived from spec 0001 acceptance criteria and Value sourcing table. `/check verify` runs these; `/test` locks the durable ones._

## UI / manual
- [ ] Launch the desktop app, sign in with a seeded `ACTIVE` `ADMIN` username (mixed case) and password -> login succeeds, `AppSession.CurrentUser` has `EmployeeId`, `Username`, `FullName`, `Email` (`null` if unset), `Role = "ADMIN"`, `IsAdmin = true`, `HomeCompanyId`, and `AssignedCompanyIds`, and `employees.last_login_at` updates -> AC-6
- [ ] Sign in with an `ACTIVE` `SUPERVISOR` by trimmed mixed case `employee_email` -> login succeeds with `Role = "SUPERVISOR"` and `IsAdmin = false` -> AC-6
- [ ] Attempt sign in for a row with `role = 'EMPLOYEE'`, or an `INACTIVE`, `RESIGNED`, or `TERMINATED` `ADMIN` or `SUPERVISOR`, or a wrong password -> sign in is rejected with an invalid credentials error -> AC-6
- [ ] Add a new employee via `EmployeeRepository.UpsertAsync` with a blank email string, then update an existing `ADMIN` employee via `EmployeeRepository.UpsertAsync` -> inserted row has `role = 'EMPLOYEE'`, `employee_email = NULL`, and `NULL` credentials; updated `ADMIN` preserves `role`, `username`, `password_hash`, and `last_login_at`; `GetAllAsync` / `GetByCodeAsync` omit login fields -> AC-3, AC-6

## Commands
- [ ] `$env:DOTNET_ROLL_FORWARD='Major'; dotnet test --no-restore --nologo` -> all 34 tests pass, verifying 20 mapped EF Core entities, zero shadow FKs, all 16 FKs to `employees(employee_id)`, delete behaviors, `ck_employees_role_credentials`, `ux_employees_username`, `ux_employees_email`, `ix_audit_logs_employee`, password hashing, and login eligibility -> AC-1, AC-2, AC-3, AC-4, AC-5, AC-8
- [ ] Inspect live PostgreSQL tables in `mct_payroll` (`\dt` or `information_schema.tables`) -> 20 public tables exist; `users`, `user_companies`, `roles`, `permissions`, and `role_permissions` are absent; `employees` and `employee_companies` exist -> AC-1, AC-5
- [ ] Inspect `employees` constraints and indexes in PostgreSQL -> `ck_employees_role_credentials` rejects `ADMIN`/`SUPERVISOR` with missing or blank `username`/`password_hash` and rejects `EMPLOYEE` with non null credentials; `ux_employees_username` rejects case insensitive duplicate usernames; `ux_employees_email` rejects case insensitive duplicate emails for `ADMIN`/`SUPERVISOR` while allowing `NULL` and regular `EMPLOYEE` rows -> AC-2, AC-3
- [ ] Inspect `pg_constraint` for foreign keys targeting `employees` -> all 16 FKs point to `employees(employee_id)` with `RESTRICT` (`NO ACTION`) everywhere except `employee_companies.employee_id` (`CASCADE`), and `audit_logs.employee_id` replaces `audit_logs.user_id` -> AC-4, AC-5
- [ ] Run `DatabaseSeeder.SeedAdminAsync` twice with varying case on `username`, `email`, or `employeeCode` -> first run creates company `"MCT"` (if missing), `ADMIN` employee `"ADMIN-001"`, and one `employee_companies` row; second run returns the existing employee without duplicating company, employee, or `employee_companies` rows -> AC-7

## Acceptance-criteria coverage
- AC-1 covered by unit tests and live PostgreSQL table check
- AC-2 covered by unit tests and PostgreSQL check constraint verification
- AC-3 covered by unit tests, PostgreSQL partial unique index verification, and blank email normalization check
- AC-4 covered by unit tests and `pg_constraint` FK audit
- AC-5 covered by unit tests and live PostgreSQL `audit_logs` / `employee_companies` check
- AC-6 covered by login happy path, denial checks, `last_login_at` update, and `EmployeeRepository` checks
- AC-7 covered by idempotent `SeedAdminAsync` verification
- AC-8 covered by `dotnet test` (34/34 passing)
