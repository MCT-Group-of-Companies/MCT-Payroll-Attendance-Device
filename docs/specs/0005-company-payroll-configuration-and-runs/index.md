# 0005. Company payroll configuration and payroll runs

**Date**: 2026-12-23
**Status**: In Progress

## Summary

Each company has its own payroll rules, and only its Supervisor can see or change them. Every rule has a start date, so a change never alters pay that was already approved. Pay is worked out in one place (`PayrollCalculator`), stays live while a cutoff (half month pay period) is open, and is saved and frozen when the Supervisor approves it. For building, this means rules, holidays, loans, attendance, and payrolls all live in PostgreSQL, scoped by company, with three database updates (v7, v8, v9).

The code is built. The v9 database update has not been run on the live database yet, and the new app version must not be used until it has.

See [rationale.md](rationale.md) for context, options considered, and reasoning.

## Architecture

```mermaid
flowchart TD
    CSV["Fingerprint device file (CSV or XLSX)"] --> IMP
    subgraph UI["WinForms screens (Supervisor)"]
        CFG["Payroll Configuration (9 tabs)"]
        ATT["Attendance"]
        PAY["Payroll Processing"]
        DED["Deductions and Loans"]
        SLIP["Payslips"]
    end
    subgraph SVC["Services (every public call checks the role and company first)"]
        IMP["AttendanceImportService + PunchMetrics"]
        CONF["PayrollConfigurationService"]
        COMP["PayrollComputationService"]
        CALC["PayrollCalculator (pure, no database)"]
        RUN["PayrollRunService"]
        LOAN["LoanService"]
    end
    CFG --> CONF
    ATT --> IMP
    PAY --> RUN
    SLIP --> RUN
    DED --> LOAN
    DED --> RUN
    RUN --> COMP
    COMP --> CONF
    COMP --> IMP
    COMP --> CALC
    CONF --> DB[("PostgreSQL on Supabase, through PayrollDbContext")]
    IMP --> DB
    LOAN --> DB
    RUN --> DB
```

| Part | Job | Code |
|---|---|---|
| Rules catalog | Names, defaults, and limits of all company settings; finds the cutoff for a date | `Services/Payroll/PayrollRules.cs` |
| Configuration | Saves and reads dated rules, categories, rates, holidays, and history | `Services/Payroll/PayrollConfigurationService.cs` |
| Attendance | Imports the device file, turns punches into late, undertime, overtime, and night minutes | `Services/Attendance/AttendanceImportService.cs`, `PunchMetrics.cs` |
| Computation | Loads rules, employees, and attendance for a cutoff | `Services/Payroll/PayrollComputationService.cs` |
| Calculator | The only place pay is computed | `Services/Payroll/PayrollCalculator.cs` |
| Payroll run | Open, edit, approve, reopen, release, 13th month | `Services/Payroll/PayrollRunService.cs` |
| Loans | Loans, cash advances, and other amounts paid over several cutoffs | `Services/Payroll/LoanService.cs` |
| Payslips | Prints and exports approved pay | `Services/PayslipDocumentService.cs` |

Paths are under `src/MCT.PayrollAttendance/`.

## Requirements

**User stories**:
- As a Supervisor, I want to set my company's salary, schedule, attendance, premium pay, allowance, deduction, contribution, and tax rules so that payroll follows how my company pays.
- As a Supervisor, I want changes in one company to stay in that company so that companies never affect each other.
- As a Supervisor, I want to review, correct, approve, and release a cutoff so that released pay is final and matches the payslips.
- As a Supervisor, I want to import the fingerprint device file so that I do not type attendance by hand.

**Acceptance criteria**:
- **AC-1**: Only a `SUPERVISOR` assigned to the company can read or change its configuration, payrolls, and loans. An `ADMIN`, or a Supervisor of another company, is refused.
- **AC-2**: An allowance or deduction category made by one company is visible, usable, and payable only in that company. The database refuses it elsewhere.
- **AC-3**: SSS, PhilHealth, Pag-IBIG, and tax rates saved by a company apply to that company only. Until it saves its own, it uses the shared starting rates.
- **AC-4**: Every configuration change has a start date and applies to cutoffs that begin on or after it. Limits on the start date are listed under *Key invariants*.
- **AC-5**: If SSS, PhilHealth, Pag-IBIG, or tax rates are missing for a cutoff, payroll stops with a message. It never treats a missing rate as zero.
- **AC-6**: Working a holiday pays normal pay by default. Holiday, rest day, night, and overtime rates can be changed per company.
- **AC-7**: Importing a device file turns punches into present, half day, absent, or unconfirmed (a punch is missing or impossible), and rejects rows for unknown, inactive, or other company employees with a reason.
- **AC-8**: A payroll moves from open to approved to released. Approved amounts do not change when salaries, rules, or names change later. An approved payroll can be reopened; a released one can never change.
- **AC-9**: A payroll cannot be approved while any employee has unconfirmed attendance or negative net pay, or when there are no active employees.
- **AC-10**: Attendance and holidays inside an approved or released cutoff cannot be changed.
- **AC-11**: A loan balance goes down only when the payroll is released, never below zero, and the loan becomes paid at zero. Reopening a payroll gives back the amount it had set aside.
- **AC-12**: Manual edits (overtime pay, attendance deduction, bonus, advance days, remarks) are saved per employee and cutoff, used at approval, and can be cleared.
- **AC-13**: 13th month pay equals the basic pay earned in the year's approved and released payrolls, divided by 12, and shows how many cutoffs it covers.
- **AC-14**: Every configuration, attendance, loan, and payroll change is written to `audit_logs` with who made it and when.
- **AC-15**: Leave is not part of this feature.

## Decision

**Chosen option**: Option 2: Dated rules per company in PostgreSQL, live pay until approval, then a saved copy

Store every rule per company with a start date, compute pay through one calculator, and save the result as fixed lines only when the Supervisor approves.

## Feature design

**Data model sketch**:

| Table | What it holds | Company scope |
|---|---|---|
| `payroll_settings` | One row per setting key and start date | `company_id`; `NULL` means shared |
| `payroll_item_types` | Built in and company categories | `company_id`; `NULL` means built in |
| `payroll_item_rules` | Dated amount, frequency, eligibility, and taxable flag of a category | `company_id` required |
| `payroll_item_rule_employees` | Chosen employees for a rule | Through the rule |
| `contribution_rates`, `tax_brackets` | Dated government rates | `company_id`; `NULL` means starting rates |
| `holidays` (v9) | Date, name, `REGULAR` or `SPECIAL`; one per company and date | `company_id` required |
| `payroll_periods` | Start, end, and payday of a cutoff | `company_id`; older rows may be shared |
| `attendance` | One row per employee and date; v9 adds the four punch times and `night_minutes` | `company_id` |
| `employees` | v9 adds `rest_days` (a number holding the weekly days off, default 65 for Saturday and Sunday) | `company_id` |
| `payrolls` | One per company and cutoff: status and totals | `company_id` required |
| `payroll_details` | One per employee: totals; v9 adds `basic_earned` and `manual_edits` (JSON) | Through `payrolls` |
| `payroll_items` | Saved pay lines with their label at approval time | Through `payroll_details` |
| `employee_deductions` | A loan: total, installment, balance, first cutoff, status | Through `employees` |
| `deduction_schedules` | The loan amount booked in one payroll | Through the loan |

```mermaid
erDiagram
    companies ||--o{ payroll_settings : sets
    companies ||--o{ payroll_item_types : owns
    companies ||--o{ contribution_rates : overrides
    companies ||--o{ tax_brackets : overrides
    companies ||--o{ holidays : observes
    companies ||--o{ employees : employs
    companies ||--o{ payrolls : runs
    payroll_item_types ||--o{ payroll_item_rules : "dated by"
    payroll_periods ||--o{ payrolls : covers
    payrolls ||--o{ payroll_details : contains
    employees ||--o{ payroll_details : "paid by"
    employees ||--o{ attendance : records
    employees ||--o{ employee_deductions : owes
    payroll_details ||--o{ payroll_items : "made of"
    payroll_item_types ||--o{ payroll_items : labels
    employee_deductions ||--o{ deduction_schedules : "repaid by"
    deduction_schedules |o--o| payroll_items : "booked as"
```

**State transitions**:

```mermaid
stateDiagram-v2
    [*] --> Open
    Open --> Approved: approve (saves and freezes pay)
    Approved --> Open: reopen (removes saved lines and booked loans)
    Approved --> Released: release (reduces loan balances)
    Released --> [*]
```

| Screen state | Stored `payrolls.status` |
|---|---|
| Open | No row, `DRAFT`, or `FOR_REVIEW` |
| Approved | `APPROVED` (approval passes through `FOR_REVIEW`) |
| Released | `DISTRIBUTED` |

Loans move between `ACTIVE` and `SUSPENDED`, and end as `PAID` or `CANCELLED`.

**API surface** (in process C# calls; every call takes the session token and company id, and returns `ServiceResult<T>`):

| Service and permission | Calls | Main errors |
|---|---|---|
| `IPayrollConfigurationService`, `ManageConfiguration` | `GetSettingsAsync`, `SaveSettingsAsync`, `ListItemsAsync`, `SaveItemAsync`, `StopItemAsync`, `SaveContributionFrequencyAsync`, `GetGovernmentRatesAsync`, `SaveContributionRatesAsync`, `SaveTaxBracketsAsync`, `ListHolidaysAsync`, `SaveHolidayAsync`, `DeleteHolidayAsync`, `GetHistoryAsync` | Value out of range, start date too early, name already used, not found in this company |
| `IPayrollConfigurationService`, `ManagePayroll` | `GetPayrollRulesAsync` | Missing rates, not a valid cutoff |
| `IPayrollRunService`, `ManagePayroll` | `ListPeriodsAsync`, `GetAsync`, `SaveEditsAsync`, `ApproveAsync`, `ReopenAsync`, `ReleaseAsync`, `ListForEmployeeAsync`, `GetThirteenthMonthAsync` | Problems to fix first, already approved, already released, changed by someone else |
| `ILoanService`, `ManageDeductions` | `ListAsync`, `CreateAsync`, `SetStatusAsync` | Invalid amounts, first cutoff already approved, loan is in an approved payroll |
| `IAttendanceImportService`, `ManageAttendance` | `ImportAsync`, `AdjustAsync`, `ListByCompanyAsync` | Unreadable file, row errors, cutoff is locked |

**Value sourcing**:

| Action | Value | Source |
|---|---|---|
| Find a cutoff | Start, end, payday | Schedule settings in effect on the 1st of that month |
| Compute pay | Rules in effect | Rows covering the cutoff's first day; company rows before shared rows, then catalog defaults (settings only) |
| Compute pay | Daily rate | Daily staff: basic salary. Monthly staff: basic salary ÷ working days per month |
| Compute pay | Basic pay | Monthly staff: half the salary. Daily staff: daily rate × days worked outside rest days |
| Compute pay | Late, undertime, overtime, night minutes | `attendance`, worked out from punches at import or correction |
| Compute pay | Holiday and rest day | `holidays` of the company and `employees.rest_days` |
| Compute pay | SSS, PhilHealth, Pag-IBIG | `contribution_rates` by monthly salary (daily rate × working days per month for daily staff) |
| Compute pay | Withholding tax | `tax_brackets` on gross pay less non taxable items, attendance deduction, and the three contributions |
| Compute pay | Loan amount | The installment, or what is left after amounts booked in other cutoffs if smaller |
| Compute pay | Manual edits | `payroll_details.manual_edits` |
| Show a saved payroll | All amounts and labels | `payroll_details` and `payroll_items`. The daily rate is not saved, so it is not shown |
| 13th month | Basic pay earned | Sum of `payroll_details.basic_earned` |
| Any action | Today | The clock of the computer running the app (`TimeProvider`) |

**Key invariants**:
- Net pay = earnings − deductions. Employer shares are shown but never change the employee's pay.
- A cutoff uses the rules in effect on its first day.
- Settings and categories cannot start before the current cutoff. Government rates cannot start before the 1st of the current month. Schedule and contribution frequency changes must start on the 1st of a month.
- A schedule change is refused when a payroll on or after its start date is already approved.
- Rate tables start at 0 and each row starts higher than the one before.
- Money is rounded to 2 decimals, with halves rounded away from zero. A monthly amount split over two cutoffs always adds up to the full amount.
- Payroll writes run in a serializable transaction (the database behaves as if changes happen one at a time). When two people collide, one gets a message and nothing is half saved.
- Database triggers also enforce status order, freeze released payrolls, and block a category from being used by another company.

**Security model**:
- `AuthorizationService` checks the live session, role, and company on each call. The rules come from [spec 0003](../0003-role-based-authorization/index.md).
- New tables have row level security on with no policies, so the public Supabase API cannot read them.
- Salaries and government contributions are personal and financial data. `audit_logs` can only be added to.

**Configuration required**: no new environment variables. The app uses the existing database connection in `.env`.

**Critical test scenarios**:
- Happy path: a payroll goes from open to approved to released and is then final, verifies **AC-8**
- Isolation: a deduction, holiday, or rate from company A never appears in company B, verifies **AC-2**, **AC-3**
- Failure: missing rates stop payroll, and unconfirmed attendance stops approval, verifies **AC-5**, **AC-9**
- Money: a loan balance changes only on release, verifies **AC-11**
- Permission: an Admin and another company's Supervisor are refused, verifies **AC-1**

## Build plan

No build approach is recorded for this project, so this order follows end to end slices. Items 1 to 8 are built.

1. [x] Company settings, categories, and dated rules, with `v6_to_v7_company_configuration.sql`, satisfies **AC-1**, **AC-2**, **AC-4**, **AC-14**
2. [x] Government rates per company, with `v7_to_v8_company_rates.sql`, satisfies **AC-3**, **AC-5**
3. [x] Punch rules, file import, corrections, and locking, satisfies **AC-7**, **AC-10**, **AC-14**
4. [x] One calculator with holiday, rest day, and night pay, satisfies **AC-6**
5. [x] Payroll runs with edits, approve, reopen, and release, with `v8_to_v9_payroll_runs.sql`, satisfies **AC-8**, **AC-9**, **AC-10**, **AC-12**, **AC-14**
6. [x] Loans and 13th month, satisfies **AC-11**, **AC-13**, **AC-14**
7. [x] Supervisor screens: configuration tabs, payroll, deductions, payslips, employee profiles; no leave screens, satisfies **AC-1**, **AC-6**, **AC-8**, **AC-12**, **AC-15**
8. [x] Automated tests and a check of the scripts and triggers on a temporary PostgreSQL, satisfies **AC-1** to **AC-14**
9. [ ] Back up the live database, then run `v8_to_v9_payroll_runs.sql` on it, satisfies **AC-6**, **AC-7**, **AC-8**, **AC-12**, **AC-13**
10. [ ] Merge `origin/dev`, bring the EF Core migrations and model snapshot back in line, and run all tests again, satisfies **AC-1** to **AC-14**

## Consequences

**Positive**:
- A rate or rule change can never alter approved pay.
- Payroll, payslips, deductions, and employee profiles always show the same numbers.
- Companies are kept apart by both the app and the database.

**Negative / tradeoffs**:
- When the government changes a rate, each company that saved its own rates must be updated by its Supervisor.
- One Supervisor can change the rates, approve, and release. No second person checks. `audit_logs` is the only control.
- Database changes must be kept in step in two places: the SQL scripts for the live database and the EF Core migrations.
- Changing the shift times does not update days already imported. Import the file again or correct those days.

**Neutral**:
- The old local data files are no longer read, and their data was not copied.
- Applied migrations need the matching app version. Run v9 first, then use the new app.

## Follow-up

Before the first real payroll:
- [ ] Run the v9 update on the live database after a backup.
- [ ] Have someone who knows payroll law confirm the starting SSS, PhilHealth, Pag-IBIG, and tax tables, and the 130%, 10%, and 130% premium rates.
- [ ] Confirm holiday pay. The default is normal pay, as asked, but Philippine rules generally require more for holiday work.
- [ ] Test the import with a real file from the fingerprint device.

Known gaps:
- [ ] Approval computes pay just before its transaction starts. An edit, attendance fix, or loan change saved by someone else in that short moment would not be in the approved pay. Recommended fix: read the data inside the same transaction.
- [ ] The locks on attendance, holidays, and schedule are also checked just before saving, so they have the same short gap.
- [ ] 13th month only counts payrolls approved in the app. Earlier cutoffs this year must be added by hand.
- [ ] Employees who leave in the middle of a cutoff get no final pay calculation.
- [ ] Position, contact, employment type, and date hired are not saved to the database.

Later, if wanted:
- [ ] Leave (removed for now) needs its own spec.
- [ ] A second person to approve payroll or rate changes.

## Rationale

Reasoning and options: see [rationale.md](rationale.md).
