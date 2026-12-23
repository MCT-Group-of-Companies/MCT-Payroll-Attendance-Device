# Verify: Role based authorization and multi company access control · spec 0003 · updated 2026-12-22
_Steps derived from spec 0003 acceptance criteria and Value sourcing table. `/check verify` runs these; `/test` locks the durable ones._

## UI / manual
- [ ] Sign in as a System Admin with zero assigned companies and `company_id = NULL` -> sign in succeeds, lands on `Admin`, sidebar shows only `System Admin` and `Employee Management`, and the Active Company Switcher is hidden in `AppHeader` -> AC-3, AC-4, AC-8
- [ ] In `System Admin` -> Companies tab, create Company A and Company B -> both appear active and `COMPANY` `CREATE` rows appear in Audit Logs -> AC-5, AC-10
- [ ] In `System Admin` -> Users tab, create a Supervisor with zero companies -> created as `INACTIVE`, auto generated `SUP-NNN` code, and sign in fails with `"Invalid email address or password."` -> AC-4, AC-6
- [ ] Assign Company A and Company B to that Supervisor (leaving Active checked) -> Supervisor becomes `ACTIVE`, `employee_companies` audit row is recorded, and raw passwords never appear in `audit_logs` -> AC-6
- [ ] Sign in as that Supervisor -> lands on `Dashboard`, `System Admin` is hidden, `AppHeader` shows Active Company Switcher ordered by `company_name` defaulting to Company A, and per page `"All Companies"` dropdowns are hidden -> AC-3, AC-8
- [ ] Switch active company in `AppHeader` from Company A to Company B -> active screen reloads scoped strictly to Company B -> AC-8
- [ ] As Admin, delete Company A while Company A has an `ACTIVE`, a `RESIGNED`, and a `TERMINATED` employee plus a single company Supervisor and a multi company Supervisor -> `ACTIVE` employee becomes `INACTIVE` with `company_id = NULL`, `RESIGNED` and `TERMINATED` statuses stay unchanged, single company Supervisor becomes `INACTIVE` with active sessions revoked (next action returns `SessionInvalidated` and logs them out), multi company Supervisor stays `ACTIVE` (next action on Company A returns `CompanyRevoked` and switches to Company B without logging `ACCESS_DENIED`), and `audit_logs` rows remain intact -> AC-1, AC-2, AC-5, AC-8
- [ ] As Admin in `Employee Management`, reassign the `INACTIVE` employee to Company B with keep inactive unchecked -> employee becomes `ACTIVE` in Company B and `EMPLOYEE` `REASSIGN` audit row is recorded -> AC-7
- [ ] As Supervisor in `Attendance`, upload an `.xlsx` file containing 2 active Company B employees, 1 other company employee, and 1 inactive employee -> only the 2 valid rows import into `attendance` while the other rows are recorded in `attendance_imports` with status `ERROR` and explicit error reasons, plus an `ATTENDANCE` `IMPORT` audit row -> AC-9
- [ ] As Supervisor, approve payroll and download a payslip for Company B -> `PAYROLL` `GENERATE_PAYROLL` and `PAYSLIP` `DOWNLOAD_PAYSLIP` rows appear in `System Admin` Audit Logs -> AC-9, AC-10
- [ ] As Admin, attempt to delete, deactivate, or demote your own Admin account or the last active Admin -> action is blocked with validation error -> AC-6
- [ ] As Admin in `System Admin` -> Audit Logs tab, filter by module (`AUTHZ`), action (`ACCESS_DENIED`), company, and date range, then paginate -> matching read only rows load cleanly -> AC-10

## Commands
- [x] `dotnet build MCT.PayrollAttendance.sln --no-restore -m:1 -nr:false -p:UseSharedCompilation=false` -> succeeds with 0 errors and 0 warnings -> AC-1, AC-10
- [x] `dotnet test tests/MCT.PayrollAttendance.Tests/MCT.PayrollAttendance.Tests.csproj --no-restore -m:1 -nr:false -p:UseSharedCompilation=false` -> all 63 tests pass (including `DbContextModelTests` 22 entity cascade metadata and `RoleBasedAuthorizationTests` permission matrix, company deletion cascades, admin safeguards, and mixed company `.xlsx` import) -> AC-1, AC-2, AC-3, AC-4, AC-5, AC-6, AC-7, AC-8, AC-9, AC-10
- [x] Query PostgreSQL `information_schema.columns` and `pg_constraint` on `mct_payroll` -> confirms `employees.company_id` and actor columns are nullable, cascade and `ON DELETE SET NULL` rules match `docs/migrations/v5_to_v6_authorization_and_cascades.sql`, and `payrolls` check constraints allow `approved_by`/`distributed_by` to become `NULL` -> AC-1

## Acceptance-criteria coverage
- AC-1 covered by migration/schema query command, `DbContextModelTests`, and company deletion manual step
- AC-2 covered by `RoleBasedAuthorizationTests` and live `SessionInvalidated` / `CompanyRevoked` manual steps
- AC-3 covered by Admin and Supervisor sign in navigation manual steps and `RoleBasedAuthorizationTests`
- AC-4 covered by companyless Admin and zero company Supervisor login steps and `RoleBasedAuthorizationTests`
- AC-5 covered by Company CRUD and company deletion cascade manual steps and `RoleBasedAuthorizationTests`
- AC-6 covered by User CRUD, company assignment, and self/last Admin safeguard steps and `RoleBasedAuthorizationTests`
- AC-7 covered by Employee CRUD, reassignment, and Supervisor escalation block steps and `RoleBasedAuthorizationTests`
- AC-8 covered by `AppHeader` Active Company Switcher, `CompanyRevoked`, and `SessionInvalidated` steps
- AC-9 covered by mixed company `.xlsx` attendance import, payroll approval, and payslip download steps and `RoleBasedAuthorizationTests`
- AC-10 covered by build/test commands, Audit Logs viewer filter step, and removal of legacy JSON stores
