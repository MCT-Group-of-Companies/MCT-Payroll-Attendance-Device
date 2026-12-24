# 0004. Company management (rename, activation, deletion, and code separation)

**Date**: 2026-12-23
**Status**: In Progress

## Summary

This decision hardens and restructures company management (renaming, deactivating, reactivating, and permanently deleting companies) so only authenticated Admins can perform these actions safely. It separates database queries, validation rules, business logic, and WinForms dialogs into the project's standard folders instead of keeping everything inside one large service class. It also adds PostgreSQL row locking, control character checks, typed name confirmation for permanent deletion, and inline error feedback in the Admin screen.

## Requirements

**User stories**:
- As a System Admin, I want to rename any company (active or inactive) with clear inline validation and duplicate checks so company names stay accurate without affecting linked payroll history.
- As a System Admin, I want to deactivate or reactivate a company with clear confirmation and automatic staff/session updates so inactive companies cannot be operated on while preserving historical records.
- As a System Admin, I want permanent company deletion to require typing the exact company name before cascading deletes run so accidental clicks never destroy payroll and attendance history.
- As a developer, I want company repositories, validators, services, and modals separated into their matching project folders so each layer can be tested and maintained independently.

**Acceptance criteria**:
- **AC-1**: Code is separated cleanly across the existing folder structure: `ICompanyRepository` and `CompanyRepository` in `src/MCT.PayrollAttendance/Data/Repositories/`, `CompanyValidator` in `src/MCT.PayrollAttendance/Services/Admin/`, `ICompanyService` and `CompanyService` in `src/MCT.PayrollAttendance/Services/Admin/` (keeping an optional `ICompanyRepository?` constructor parameter for existing test compatibility), `CompanyFormValidator` in `src/MCT.PayrollAttendance/Forms/Validation/`, and `CompanyEditorModal` plus `DeleteCompanyConfirmModal` in `src/MCT.PayrollAttendance/Forms/Modals/`.
- **AC-2**: Every operation (`ListAsync`, `CreateAsync`, `UpdateAsync`, `SetActiveAsync`, `DeleteAsync`) enforces live PostgreSQL Admin authorization via `IAuthorizationService.AuthorizeAsync(sessionToken, Permission.ManageCompanies, ...)`, returning `SessionInvalidated` or `Denied` (and writing `ACCESS_DENIED` to `audit_logs`) for any non Admin (`SUPERVISOR` or `EMPLOYEE`), inactive user, or expired/revoked session.
- **AC-3**: Both `CompanyFormValidator` (UI) and `CompanyValidator` (backend) enforce the same rules: `companyId > 0` for targeted operations; raw `companyName` checked for control characters (`char.IsControl`) before trimming; trimmed `companyName` required and 1 to 50 characters.
- **AC-4**: `UpdateAsync` (rename) works for both active and inactive companies, opens the database transaction before reading or checking duplicates, acquires a PostgreSQL row lock (`FOR UPDATE` guarded by `db.Database.IsNpgsql()`) on the target company, enforces case insensitive uniqueness against other companies (`Conflict` on duplicate or PostgreSQL `23505` unique violation, `NotFound` if missing), treats an unchanged exact trimmed name (`StringComparison.Ordinal`) as a clean no op (returning the current `CompanyDto` without updating `updated_at` or writing a redundant `UPDATE` audit row), builds the returned `CompanyDto` before committing, and logs `UPDATE` with `table_name = "companies"` and old/new JSON snapshots to `audit_logs` (`module = "COMPANY"`).
- **AC-5**: `SetActiveAsync` opens the transaction before locking `FOR UPDATE` (`IsNpgsql()` guarded), treats a matching state (`entity.IsActive == isActive`) as an idempotent no op (no `updated_at` or `audit_logs` write), and when deactivating (`isActive == false`) sets `ACTIVE` regular employees in that company (`company_id == companyId` only, fixing the `CompanyId == null` bug) to `INACTIVE` (preserving `'RESIGNED'` and `'TERMINATED'`), sets `ACTIVE` supervisors with zero remaining active companies to `INACTIVE` while revoking all their active `auth_sessions` (`RevokedAt == null`), updates `Supervisor.CompanyId` to their first remaining active company (ordered by `CompanyName` ignoring case) when `CompanyId == companyId || CompanyId == null`, builds `CompanyDto` before commit, and logs `DEACTIVATE` or `REACTIVATE` to `audit_logs`. Reactivating leaves previously inactivated staff `INACTIVE`.
- **AC-6**: `DeleteAsync` opens the transaction before locking `FOR UPDATE`, sets `SET LOCAL app.allow_cascade_delete = 'on'` on PostgreSQL, removes the company (cascading `employee_companies`, `attendance_files`, `attendance_imports`, `attendance`, and `payrolls`), sets affected `ACTIVE` regular employees (`company_id = NULL`, `status = 'INACTIVE'`), inactivates single company `ACTIVE` supervisors while revoking their active `auth_sessions`, updates multi company supervisors' home `company_id` when needed, and writes `DELETE` to `audit_logs` (`company_id = NULL`, `record_id = companyId`, `OldValues` snapshot, and `NewValues` counts of inactivated staff).
- **AC-7**: WinForms UI (`CompanyEditorModal`, `DeleteCompanyConfirmModal`, and `SystemAdminControl`) passes async submit callbacks into the modals so they disable buttons while running, keep the dialog open on `ValidationError` / `Conflict` / `NotFound` to display an inline error banner, remove `MaxLength = 50` silent truncation so >50 char inputs show inline validation, require typing the exact company name (`StringComparison.Ordinal`) in `DeleteCompanyConfirmModal` to enable permanent deletion, close and delegate `SessionInvalidated` / `Forbidden` to `AppServices.HandleAuthorizationFailure`, wrap action handlers in `try/catch` for transient DB errors (`NpgsqlException`, `TimeoutException`, `DbUpdateException`), and call `RefreshAllAsync()` after every mutation.
- **AC-8**: Automated unit tests in `MCT.PayrollAttendance.Tests` (using SQLite in memory) verify `CompanyFormValidator`, `CompanyValidator`, `CompanyRepository`, `CompanyService` (Admin only enforcement, non Admin `ACCESS_DENIED`, rename no op vs case change vs duplicate conflict, deactivate/reactivate idempotency and staff/session rules including the `CompanyId == null` fix, hard delete cascade and staff inactivation) without requiring a live PostgreSQL server.

## Decision

**Chosen option**: Option 2: Separate Repository, Validators, Service, and Modals with PostgreSQL row locking

We will separate company persistence into `ICompanyRepository`, input rules into `CompanyValidator` and `CompanyFormValidator`, transaction orchestration into `CompanyService`, and UI feedback plus typed delete confirmation into `Forms/Modals/`, while reusing the existing database schema from spec `0003`.

## Feature design

**Data model sketch**:

Reuses existing PostgreSQL tables from `docs/payroll_schema_v4.sql` and spec `0003` (`companies`, `employees`, `employee_companies`, `auth_sessions`, and `audit_logs`), plus adds a case insensitive functional unique index (`ux_companies_name_lower` on `LOWER(company_name)`) via an EF Core migration so concurrent case variants cannot commit. `ICompanyRepository` accepts a shared `PayrollDbContext` for transactional methods so `FOR UPDATE`, staff updates, session revocation, and `audit_logs` writes execute atomically in one transaction.

**State transitions**:

`Active (is_active = true)` <-> `Inactive (is_active = false)` -> `Deleted (hard delete with cascade)`

**API surface**:
| Method | Layer | Key inputs | Key outputs | Auth | Key errors |
|---|---|---|---|---|---|
| `ListAsync` | `ICompanyService` | `sessionToken`, `includeInactive` | `IReadOnlyList<CompanyDto>` | `ADMIN` (`ManageCompanies`) | `SessionInvalidated`, `Forbidden` |
| `CreateAsync` | `ICompanyService` | `sessionToken`, `companyName`, `isActive` | `CompanyDto` | `ADMIN` (`ManageCompanies`) | `ValidationError`, `Conflict`, `Forbidden` |
| `UpdateAsync` | `ICompanyService` | `sessionToken`, `companyId`, `companyName` | `CompanyDto` | `ADMIN` (`ManageCompanies`) | `ValidationError`, `NotFound`, `Conflict`, `Forbidden` |
| `SetActiveAsync` | `ICompanyService` | `sessionToken`, `companyId`, `isActive` | `CompanyDto` | `ADMIN` (`ManageCompanies`) | `ValidationError`, `NotFound`, `Forbidden` |
| `DeleteAsync` | `ICompanyService` | `sessionToken`, `companyId` | `DeleteCompanyResult` | `ADMIN` (`ManageCompanies`) | `ValidationError`, `NotFound`, `Forbidden` |

**Value sourcing**:
| Action | Value produced / displayed | Source |
|---|---|---|
| `ListAsync` | `ActiveEmployeeCount`, `AssignedSupervisorCount` | Computed in `CompanyRepository` from `employees` (`role = 'EMPLOYEE'`, `status = 'ACTIVE'`) and `employee_companies` joined with `employees` (`role = 'SUPERVISOR'`, `status = 'ACTIVE'`) |
| `CreateAsync` | New `CompanyDto`, `CREATE` audit JSON | `companyName` input param (trimmed), `isActive` input param, `0, 0` initial staff counts, `auth.Actor.EmployeeId` |
| `UpdateAsync` | Renamed `CompanyDto`, `OldValues`/`NewValues` audit JSON | `companyName` input param (trimmed), `companies` row locked `FOR UPDATE` inside transaction, `auth.Actor.EmployeeId` from `AuthorizationService` |
| `SetActiveAsync` | Updated `CompanyDto`, `audit_logs` inactivated counts | `companies.is_active` updated inside transaction; inactivated counts written to `audit_logs.new_values` from updated `employees` and `employee_companies` |
| `DeleteAsync` | `DeleteCompanyResult` counts | Counted from affected `employees` and `employee_companies` before/after `companies` removal inside the transaction |
| `DeleteCompanyConfirmModal` | Typed confirmation match | Compares raw user input text (`StringComparison.Ordinal`) directly against `CompanyDto.CompanyName` |

**Key invariants**:
- Only `ADMIN` users with an active `auth_sessions` row and `employees.status == "ACTIVE"` can read or mutate companies.
- `company_name` is always trimmed, 1 to 50 characters, free of control characters, and case insensitively unique.
- Deactivating or deleting a company never touches employees outside that company (`company_id == companyId`) and never overwrites `'RESIGNED'` or `'TERMINATED'` statuses.
- Every company mutation writes an `audit_logs` row (`module = "COMPANY"`) inside the same database transaction.

**Security model**:
- `AuthorizationService.AuthorizeAsync(sessionToken, Permission.ManageCompanies, targetCompanyId: companyId, targetRecordId: companyId)` runs first on every service method.
- Non Admin callers receive `ServiceErrorCode.Forbidden` and trigger an `ACCESS_DENIED` row in `audit_logs` (`module = "AUTHZ"`).
- `CompanyRepository` uses parameterized EF Core queries and PostgreSQL `SELECT ... FROM companies WHERE company_id = {0} FOR UPDATE` (`FromSqlInterpolated`) inside transactions to prevent concurrent rename/delete races.
- `DeleteCompanyConfirmModal` requires exact typed company name confirmation in the UI before calling `DeleteAsync`.

## Build plan

1. [x] Add a case insensitive unique index (`LOWER(company_name)`) on `companies` and extract `ICompanyRepository` and `CompanyRepository` into `src/MCT.PayrollAttendance/Data/Repositories/CompanyRepository.cs` accepting a shared `PayrollDbContext` for transactional `FOR UPDATE` locking (`IsNpgsql()` guarded) and parameterized queries, satisfies **AC-1**, **AC-4**, **AC-5**, **AC-6**.
2. [x] Create `CompanyValidator` in `src/MCT.PayrollAttendance/Services/Admin/CompanyValidator.cs` and `CompanyFormValidator` in `src/MCT.PayrollAttendance/Forms/Validation/CompanyFormValidator.cs` checking control characters before trimming and enforcing 1 to 50 character limits, satisfies **AC-1**, **AC-3**.
3. [x] Refactor `CompanyService` (`src/MCT.PayrollAttendance/Services/Admin/CompanyService.cs`) and `AppServices` wiring to use `ICompanyRepository` and `CompanyValidator`, opening transactions before locks/duplicate checks, mapping `23505` unique violations to `Conflict`, building DTOs before commit, fixing the `CompanyId == null` employee filter bug, adding ordinal/state no op guards, and preserving `AuthorizationService` + `audit_logs` guarantees, satisfies **AC-2**, **AC-4**, **AC-5**, **AC-6**.
4. [x] Upgrade `CompanyEditorModal` (async submit callback, inline validation, inline error banner, remove `MaxLength = 50` truncation), add `DeleteCompanyConfirmModal` (exact ordinal company name confirmation) in `src/MCT.PayrollAttendance/Forms/Modals/`, and update `SystemAdminControl` (`src/MCT.PayrollAttendance/Forms/Pages/SystemAdminControl.cs`) to handle non auth service errors, wrap handlers in `try/catch`, and call `RefreshAllAsync()`, satisfies **AC-7**.
5. [x] Add automated unit tests in `tests/MCT.PayrollAttendance.Tests/` using SQLite in memory covering validators, repository, service authorization, rename, activation, and deletion flows, satisfies **AC-8**.

## Consequences

**Positive**:
- Company management matches the clean four layer folder structure used across authentication (`0002`).
- Concurrent rename/delete races and accidental permanent deletions are guarded at both UI and database transaction levels.

**Negative / tradeoffs**:
- Introduces four new files/types (`ICompanyRepository`, `CompanyValidator`, `CompanyFormValidator`, `DeleteCompanyConfirmModal`) that `AppServices` and tests must wire up.

**Neutral**:
- Requires an EF Core migration to add the case insensitive unique index `ux_companies_name_lower` on `companies`.
