# 0001. Rationale: Merge users into employees

## Context

The current database design in `docs/payroll_schema_v3.sql` defines `users` and `employees` as two separate tables with no link between them. `users` stores login credentials and is referenced by seven audit and action columns across payroll, attendance, deductions, adjustments, company access, and audit logs. `employees` stores payroll identity (`company_id`, `employee_code`, `employee_name`, `employee_email`, `department`, `status`) and is referenced by seven payroll and attendance tables.

In the business domain, every person who logs into the desktop application (Admins and Supervisors) is an employee who also receives payroll. Regular staff receive payroll and attendance tracking but do not log into the system. Keeping two unrelated tables duplicates personal data (`full_name` versus `employee_name`, `email` versus `employee_email`, `is_active` versus `status`), creates sync bugs when an employee resigns or changes email, and prevents tying an actor's actions directly to their employee record.

There is also drift between the SQL schema and the C# code. `docs/payroll_schema_v3.sql` still defines `roles`, `permissions`, `role_permissions`, and `users.role_id`, whereas `PayrollDbContext.cs` and `SecurityEntities.cs` on the current branch already simplified authorization to a single `is_admin` boolean on `users`. A single `is_admin` flag cannot distinguish between Admins and Supervisors, while keeping three separate RBAC (role based access control) tables adds complexity the current app does not use.

The application is still in active development with 64 C# source files and localized data layer references (`Data/`, `AppSession.cs`, and `DbContextModelTests.cs`), making now the lowest cost point to align the schema and EF Core model.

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

## Rationale

Every user who signs into the application (Admins and Supervisors) is also an employee on payroll, while regular employees never log in. Because every row is an employee and only a subset are login users, `employees` is the natural primary entity and avoids renaming the seven payroll and attendance tables that already depend on `employee_id`.

Modeling `role` as a constrained `VARCHAR(50)` column on `employees` resolves the drift between `payroll_schema_v3.sql` and `PayrollDbContext.cs`, directly supports the Admin and Supervisor split, and removes three unused RBAC tables. Keeping `employee_companies` alongside `employees.company_id` preserves the distinction between an employee's single home payroll company and the multiple companies an Admin or Supervisor may manage.
