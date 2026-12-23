# 0004. Company management — Rationale & Context

## Context

Company creation already works in the Admin screen, while rename, deactivation, reactivation, and permanent deletion need stronger security, clearer separation of code, and safer user confirmation. Currently `CompanyService` mixes Entity Framework Core (the C# database layer) queries, input checks, and transaction rules in one 573 line file, reads entities before opening a transaction, builds DTOs after commit, lacks a `FOR UPDATE` row lock, and has a bug in `ApplyCompanyLossStaffRulesAsync` that also inactivates active employees whose `CompanyId` is `NULL`. In addition, the database schema only has a case sensitive unique index on `company_name`, `CompanyEditorModal` closes before service errors can be shown inline, and `SystemAdminControl` does not catch transient database exceptions.

The application runs on C# .NET WinForms backed by PostgreSQL, with centralized live authorization in `AuthorizationService` (from spec `0003`) and separate frontend/backend validators established in spec `0002`. Every company change affects active employees, multi company supervisors, active sessions, and immutable `audit_logs`. Without clear layer separation and strict guards, concurrent edits, non admin calls, or accidental permanent deletions can leave staff in an inconsistent state or fail silently in the desktop UI.

## Options considered

### Option 1: Keep all logic in CompanyService and only patch UI modals

Leave database queries, validation, and transaction rules inside `CompanyService` and only add the typed delete confirmation modal and inline modal error banner.

**Pros**:
- Fastest short term edit with fewer new files.
- Zero changes to `AppServices` wiring or constructor dependencies.

**Cons**:
- Violates the project's repository and validator folder separation established in spec `0002`.
- Makes unit testing validation and persistence rules independently harder.

### Option 2: Separate Repository, Validators, Service, and Modals with PostgreSQL row locking

Extract `ICompanyRepository` (`Data/Repositories/`) and `CompanyValidator` (`Services/Admin/`), add `CompanyFormValidator` (`Forms/Validation/`), keep orchestration and transactions in `CompanyService`, and upgrade `CompanyEditorModal` and `DeleteCompanyConfirmModal` (`Forms/Modals/`).

**Pros**:
- Matches the exact folder structure and separation of concerns used by authentication (`0002`).
- Allows independent unit testing of frontend validation, backend validation, repository queries, and service orchestration.
- Adds `FOR UPDATE` row locking and control character checks without any database schema migration.

**Cons**:
- Adds several small files (`ICompanyRepository`, `CompanyValidator`, `CompanyFormValidator`, `DeleteCompanyConfirmModal`) and updates `AppServices` wiring.

## Rationale

Spec `0002` established a clear four layer pattern across `Data/Repositories/`, `Services/`, `Forms/Validation/`, and `Forms/Modals/`. Applying the same pattern to company management keeps `CompanyService` focused on authorization, transaction boundaries, staff cascade rules, and audit logging while delegating raw EF Core queries to `CompanyRepository` and input checks to `CompanyValidator`. Adding `FOR UPDATE` row locking and control character rejection closes concurrency and input gaps with zero schema migration risk.
