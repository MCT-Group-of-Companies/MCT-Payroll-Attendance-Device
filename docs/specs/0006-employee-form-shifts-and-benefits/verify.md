# Verify: employee-form-shifts-and-benefits · spec 0006 · updated 2026-12-24
_Steps derived from spec 0006 acceptance criteria. `/check verify` runs these; `/test` locks the durable ones._

## UI / manual
- [ ] Open Add Employee as Admin → verify Position, Contact Number, and Employment Type are gone; Shift defaults to `Morning` (`Morning` / `Night` options); Status defaults to `Active` (`Active` / `Inactive`); Date Hired defaults to local today; Working Days defaults to Mon–Fri (`0111110`); all 5 Statutory Benefits (`SSS`, `PhilHealth`, `Pag-IBIG`, `CashBond`, `Others`) are unchecked with disabled `0.00` inputs → AC-1
- [ ] Create an employee with `Night` shift, `SSS = 1125`, `CashBond = 500`, `Others = 250`, and blank Email → reopen in Edit Employee and verify all values load from PostgreSQL (`employees`, `employee_salaries`, `employee_benefits`) → AC-1, AC-7
- [ ] In Edit Employee, uncheck `PhilHealth` (previously `625`) → verify its input disables and resets to `0.00`, and saving stores `has_philhealth = false` and `philhealth_amount = 0.00` in `employee_benefits` → AC-2
- [ ] In Employee Management, verify columns (`Employee ID`, `Full Name`, `Company`, `Shift`, `Status`, `Basic Salary`, `Date Hired`, `Actions`), filter by `Shift` (`All Shifts`, `Morning`, `Night`), and export CSV to confirm `Shift` and `Date Hired` appear → AC-3
- [ ] Submit Add/Edit Employee with invalid inputs (blank or 1-char Full Name, malformed Email, `BasicSalary <= 0`, future Date Hired, zero Working Days, or negative checked benefit) → verify inline errors appear and modal stays open without calling the database → AC-4, AC-6
- [ ] Submit Add/Edit Employee with an Email already used by another employee or Admin/Supervisor → verify modal enters busy state (`Saving...`, blocks `Cancel` / `Esc` / close) and displays the inline error banner without closing → AC-6, AC-7
- [ ] Sign in as Supervisor and open Add/Edit Employee → verify Company dropdown is locked to active assigned company and `EmployeeService.ListAsync` shows only regular `EMPLOYEE` rows for that company → AC-8

## Commands
- [ ] `dotnet test tests/MCT.PayrollAttendance.Tests/MCT.PayrollAttendance.Tests.csproj --no-restore -m:1 /nodeReuse:false -p:OutputPath=bin\TestBuild\` → all 107 unit tests pass (including `DbContextModelTests` and `EmployeeFormShiftsAndBenefitsTests`) → AC-2, AC-4, AC-5, AC-7, AC-8

## Acceptance-criteria coverage
- AC-1: UI steps 1, 2 · AC-2: UI step 3 + Commands · AC-3: UI step 4 · AC-4: UI step 5 + Commands · AC-5: Commands · AC-6: UI steps 5, 6 · AC-7: UI steps 2, 6 + Commands · AC-8: UI step 7 + Commands
