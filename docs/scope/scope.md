# Project Scope

**Workflow:** Beta

## At a glance

| Feature | Status | Spec |
|---|---|---|
| Role based authorization and multi company access control | in-progress | [0003](../specs/0003-role-based-authorization/index.md) |
| Company management | in-progress | [0004](../specs/0004-company-management/index.md) |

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

## Deferred

- PostgreSQL persistence for `payroll_periods`, `payrolls`, `payroll_details`, and `employee_deductions` calculation workflows (from spec 0003)
- Periodic `audit_logs` export and archival policy (from spec 0003)
