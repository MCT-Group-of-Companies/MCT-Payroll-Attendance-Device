# Rationale: 0007. Multi company assignments, withholding tax, editable employee code, and user account payroll fields

## Context

Three related gaps currently exist across the employee and user account workflows. First, regular employees can only belong to one company via `employees.company_id`, while Supervisors use `employee_companies` and Admins have no selectable company assignments in `UserAccountEditorModal`. Second, `ReassignEmployeeCompanyModal` only offers a single company dropdown for regular employees, `AddEmployeeModal` lacks `Withholding Tax` under Statutory Benefits and keeps `Employee Code` hidden or non editable, and `UserAccountEditorModal` omits payroll fields (`Basic Salary`, `Shift`, `Date Hired`, `Working Days`, and `Statutory Benefits`).

Maintaining both `employees.company_id` and `employee_companies` creates two competing sources of truth. As multi company support expands to regular employees, Admins, and Supervisors, keeping `company_id` on `employees` forces every service and UI screen to reconcile which column wins when companies are added, reassigned, or deactivated.

## Options considered

### Option 1: Cut over to `employee_companies` as the sole company membership store

Backfill any remaining `employees.company_id` values into `employee_companies`, drop `employees.company_id`, add `has_withholding_tax` and `withholding_tax_amount` to `employee_benefits`, add a case insensitive unique index on `employee_code`, and share `EmployeeFormValidator` across `AddEmployeeModal` and `UserAccountEditorModal`.

**Pros**:
- Eliminates dual storage drift between `employees.company_id` and `employee_companies`.
- Compile time C# checks catch every remaining `CompanyId` caller immediately.
- Reuses `EmployeeFormValidator` and `EmployeeValidator` so Employee and User Account modals never diverge on validation.

**Cons**:
- Requires updating all existing `CompanyId` and `HomeCompanyId` references across repositories, services, UI grids, and tests in one coordinated change.

### Option 2: Keep `employees.company_id` as a primary company alongside `employee_companies`

Retain `employees.company_id` as a required or nullable primary company column while storing extra companies in `employee_companies`.

**Pros**:
- Fewer changes to existing single company queries and DTOs.

**Cons**:
- Every create, edit, reassign, and company deactivation flow must keep two structures in sync and decide which company is primary when the primary company is removed.

## Rationale

Option 1 was chosen because `employee_companies` already exists in PostgreSQL and EF Core (introduced in spec 0001 and used for Supervisors in spec 0003), and removing `employees.company_id` completely avoids dual write sync bugs and primary company ambiguity. Because this is a single desktop C# solution with 122 source files and an existing test suite, updating all `CompanyId` references directly is lower risk than maintaining a permanent two store bridge.

Sharing `EmployeeFormValidator` and `EmployeeValidator` across `AddEmployeeModal` and `UserAccountEditorModal` also directly extends the layered pattern established in spec 0006, ensuring `Withholding Tax`, `Working Days`, `Shift`, `Date Hired`, `Basic Salary`, and case insensitive `Employee Code` uniqueness behave identically everywhere.
