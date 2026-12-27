# 0008. Employee deductions and contributions

**Date**: 2026-12-27
**Status**: In Progress

## Summary

Deductions are set in two places, each with its own job. Payroll Configuration holds the company rules (rates, tax table, schedules), and the Payroll & Deductions tab in Employee Management says how those rules apply to one person. This fixes four gaps where what people enter does not match what payroll deducts. For building, it means one new table, a few new columns, a small change to the calculator, and an editable employee tab.

## Requirements

**User stories**:
- As a Supervisor, I want each employee to follow the company rates by default so that I only type an amount for real exceptions.
- As a Supervisor, I want to see and change one person's deductions, loans, and cash bond in one tab so that I do not search several screens.
- As a Supervisor, I want every amount on the screen to be the amount payroll uses so that payslips hold no surprises.

**Acceptance criteria**:
- **AC-1**: For each employee and company, SSS, PhilHealth, and Pag-IBIG each have a dropdown: `Company rate`, `Custom amount`, or `Not enrolled`. Withholding tax has `Tax table`, `Custom amount`, or `Exempt`. The defaults are `Company rate` and `Tax table`.
- **AC-2**: With `Company rate`, payroll uses the company's dated rates for the employee and employer shares. With `Custom amount`, the typed monthly amount replaces the employee share only. With `Not enrolled`, both shares are zero. When an employee has no gross pay in a cutoff, both shares and the tax are zero for that cutoff, and the row shows a note.
- **AC-3**: A custom amount must be from 0.01 to 10,000,000.00. A blank or zero amount is refused with a message beside the field, and is never saved as a zero deduction.
- **AC-4**: With `Tax table`, tax is computed from the tax table. With `Custom amount`, the typed monthly amount is used. With `Exempt`, no tax is deducted.
- **AC-5**: Each of SSS, PhilHealth, and Pag-IBIG can be active in only one active company per employee. Turning one on in a second company is refused. Someone already enrolled in several companies when the upgrade runs keeps them, sees a note on the payroll row, and can still have other settings saved. Tax is set separately in each company.
- **AC-6**: Every loan, cash advance, other deduction, and cash bond belongs to one company. Only that company's payroll deducts it, and only that company's Supervisor sees it.
- **AC-7**: A cash bond has a target and an amount per payroll. Payroll deducts it until the target is reached. The amount held counts only released payrolls. The owning company's Supervisor can record its return once, in full, with a date and an optional note, even after the employee has left that company.
- **AC-8**: The `Others` and `CashBond` boxes are gone from the employee form. Other deductions are either a named company category or a named amount with a balance, and the payslip shows that name.
- **AC-9**: The Payroll & Deductions tab shows the four settings, the employee's loans and cash bond, the company categories that apply, and the employer share. The employer share is view only and never lowers net pay.
- **AC-10**: Withholding tax can be deducted `Every payroll` (default) or on the `Second cutoff only`. On the second cutoff, the tax covers the taxable pay of the whole month. The start date is shown, and choosing this option shows a warning that must be confirmed before saving.
- **AC-11**: If an active employee has no saved settings for the company, payroll shows a problem on that row and cannot be approved. It never treats missing settings as zero.
- **AC-12**: Only a Supervisor assigned to the company can read or change these settings. An Admin, or a Supervisor of another company, is refused. Every change is written to `audit_logs` with the old and new values.
- **AC-13**: Approved and released payrolls keep their saved amounts after the upgrade and after any later change.
- **AC-14**: The upgrade carries over existing data by the rules in *Migration plan*, and a review script lists every employee whose open payroll may change.
- **AC-15**: Approval never saves stale amounts. If settings, loans, or first cutoff pay changed since the amounts were computed, nothing is saved and the Supervisor is asked to reload.
- **AC-16**: With tax on the second cutoff, the payroll screen lists each person whose tax from the first cutoff will not be collected, with the amount. Approval asks the Supervisor to confirm that list.
- **AC-17**: When an employee changes companies, or a company is deactivated or reactivated, each contribution keeps its setting and custom amount and never becomes active in a second company.

## Decision

**Chosen option**: Option 1: Company rules in configuration, with settings per employee and company

Keep the existing rates, tax table, categories, and loans. Add a settings row per employee, company, and contribution that says whether to follow the company rule, use a custom amount, or skip it.

**Implementation skills**: `mct-design-engineer` (local, `.agents/skills/mct-design-engineer/`) · `winforms-visual-qa` (local, `.agents/skills/winforms-visual-qa/`)

This replaces parts of two earlier specs: the Statutory Benefits fields in [0006](../0006-employee-form-shifts-and-benefits/index.md) (AC-1, AC-2) and [0007](../0007-multi-company-withholding-and-account-fields/index.md) (AC-1, AC-5). The rest of both specs still stands.

## Rationale

Reasoning and options: see [rationale.md](rationale.md).

## Feature design

**Where each thing is set**:

| Item | Payroll Configuration (company) | Payroll & Deductions tab (one person) |
|---|---|---|
| SSS, PhilHealth, Pag-IBIG | Rates and schedule (exists) | Dropdown and custom amount |
| Withholding tax | Tax table (exists) and schedule (new) | Dropdown and custom amount |
| Loans, cash advances, other amounts with a balance | Nothing | Add, pause, resume, cancel |
| Cash bond | Nothing | Add, pause, resume, record return |
| Company categories, such as Uniform | Add and edit, choose who is covered (exists) | View only |
| Employer contributions | Employer share in the rates (exists) | View only |

The Deductions page stays as the summary for all employees in one cutoff (half month pay period). Its loans window stays and uses the same service.

**Data model sketch**:

| Table | Change | Fields and rules |
|---|---|---|
| `employee_deduction_settings` | New | `setting_id` (primary key); `employee_id` and `company_id` (required, two separate foreign keys, both `ON DELETE CASCADE`); `deduction_type` (`SSS`, `PHILHEALTH`, `PAGIBIG`, `TAX`); `mode` (`COMPANY_RATE`, `CUSTOM`, `NOT_ENROLLED`); `custom_amount` `numeric(15,2)`, nullable; `updated_by` (nullable foreign key to `employees`, `ON DELETE SET NULL`); `created_at`; `updated_at` |
| | Rules | Unique on `employee_id`, `company_id`, `deduction_type`. Check: `custom_amount > 0` when `mode = 'CUSTOM'`, otherwise it is null |
| `employee_deductions` | Add columns | `company_id` (nullable foreign key, `ON DELETE CASCADE`, indexed with `status`; the app always fills it for new rows); `returned_amount` `numeric(15,2)`, `returned_on` `date`, `returned_by` (nullable, `ON DELETE SET NULL`), `return_note` `varchar(250)`, all nullable |
| | Rules | `status` also allows `RETURNED` |
| `payroll_details` | Add column | `taxable_income` `numeric(15,2)`, nullable. Null means the row was saved before this change |
| `payroll_item_types` | Add row | `CASH_BOND`, "Cash Bond", `DEDUCTION`, shared by all companies |
| `employee_benefits` | No longer read or written | Kept for one release as a backup, then dropped |

- One employee has many settings rows: exactly four for each company they work in.
- For tax, `COMPANY_RATE` shows as `Tax table` and `NOT_ENROLLED` shows as `Exempt`.
- The settings do not point to `employee_companies`, because saving an employee deletes and recreates those links, which would erase the settings.
- Settings have no start date, the same as salary today. A change applies to every payroll that is not yet approved.

**State transitions for a cash bond**:

| From | Action | To |
|---|---|---|
| `ACTIVE` | Pause | `SUSPENDED` |
| `SUSPENDED` | Resume | `ACTIVE` |
| `ACTIVE` | A released payroll reaches the target | `PAID` (shown as "Complete") |
| `ACTIVE`, `SUSPENDED`, `PAID`, with money held | Record return | `RETURNED` (final) |
| `ACTIVE`, `SUSPENDED`, with nothing held | Cancel | `CANCELLED` (final) |

Loans, cash advances, and other deductions keep their current states.

**Service surface** (C# services; there is no web API):

| Service and method | Key inputs | Key outputs | Permission | Key errors |
|---|---|---|---|---|
| `EmployeeDeductionSettingsService.GetAsync` (new) | session, company, employee | Four settings, `updated_at` of each | `ManageDeductions` | `NotFound`, `Forbidden` |
| `EmployeeDeductionSettingsService.SaveAsync` (new) | session, company, employee, four settings, the `updated_at` values that were shown | Saved settings | `ManageDeductions` | `ValidationError`, `Conflict` |
| `LoanService.ListAsync` (changed) | session, company, optional employee | Loans and bonds of this company | `ManageDeductions` | `Forbidden` |
| `LoanService.CreateAsync` (changed) | as today, plus type `CASH_BOND` | Saves `company_id` | `ManageDeductions` | `ValidationError` |
| `LoanService.ReturnBondAsync` (new) | session, company, deduction, date, note | Amount returned | `ManageDeductions` | `ValidationError`, `Conflict` |
| `LoanService.SetStatusAsync` (changed) | as today, now in a serializable transaction | Status | `ManageDeductions` | Refuses `RETURNED`, `PAID`, and `CANCELLED`; `Conflict` |
| `PayrollRunService.ApproveAsync` (changed) | also a flag that the warnings were confirmed | Approved sheet | `ManagePayroll` | `Conflict` when amounts changed, `ValidationError` when warnings are not confirmed |
| `PayrollConfigurationService.SaveContributionFrequencyAsync` (changed) | also accepts `WITHHOLDING_TAX`, with `EVERY_PERIOD` or `SECOND_CUTOFF` only | Start date | `ManageConfiguration` | `ValidationError` |
| `PayrollConfigurationService.GetPayrollRulesAsync` (changed) | as today | Also returns settings per employee, the contributions each employee has active in several companies, and loans filtered by `company_id` | `ManagePayroll` | as today |

**Value sourcing**:

| Action | Value | Source |
|---|---|---|
| Compute SSS, PhilHealth, Pag-IBIG | Employee share | `CUSTOM`: `custom_amount`. `COMPANY_RATE`: `contribution_rates` at the monthly salary |
| | Employer share | `contribution_rates`, also when the employee share is custom |
| | Monthly salary | Daily rate x `working_days_per_month` (exists) |
| | Amount this cutoff | Full monthly amount on a single cutoff schedule, otherwise the existing `HalfOf` split |
| Compute tax | Taxable pay | As today: gross, less nontaxable items, attendance deduction, and the three employee shares. Now also kept on `PayrollResult` and saved in `taxable_income` |
| | Tax, every payroll | Existing `ComputeTax` on this cutoff |
| | Tax, second cutoff only | `2 x ComputeTax((first cutoff taxable + this taxable) / 2)`, rounded to centavos |
| | First cutoff taxable | `payroll_details.taxable_income` of the approved or released first cutoff, same month, company, and employee. No row for this employee means 0. See *Second cutoff tax* for an open or missing first cutoff |
| | Custom tax | `custom_amount`, split like the contributions |
| Warn about uncollected tax | Who | Employees with `taxable_income` above 0 in the approved first cutoff who are not in the second cutoff, or have no gross pay in it |
| | Amount | `Tax table`: `2 x ComputeTax(first cutoff taxable / 2)`. `Custom amount`: `custom_amount`. `Exempt`: not listed |
| Show the tab | Amounts for this cutoff, employer share, categories that apply | The employee's row from `PayrollRunService.GetAsync` for the current cutoff. When it is approved or released, the figures are labeled "Approved for" and the period. With no row, they show "Not available" |
| Show a bond | Target, held, left to collect | `total_amount`, `total_amount - balance`, `balance` |
| Return a bond | Amount returned | `total_amount - balance` at that moment, inside the transaction |
| | Date | Supervisor input, today by default, not in the future |
| Block a second enrollment | Other company's enrollment | Settings rows of the same employee and type, where the company is active and still linked in `employee_companies` |

**Rules when companies change**

Run these after the final links are known, in the same transaction. They apply when a regular employee is created, edited, or reassigned, and when a company is deactivated or reactivated. "Final companies" means the active companies the employee is linked to. If there are none, change nothing.

For SSS, PhilHealth, and Pag-IBIG, handle each one separately:
1. Create a `NOT_ENROLLED` row for each final company that has none.
2. For any company that is not a final company but is still enrolled, remember its mode and custom amount, then set it to `NOT_ENROLLED`. If there are several, remember the one with the lowest `company_id`.
3. If no final company is enrolled and something was remembered, copy it to the final company with the lowest `company_id`.
4. If the employee had no rows at all before, set the final company with the lowest `company_id` to `COMPANY_RATE`.
5. Otherwise change nothing. A person who was deliberately not enrolled stays that way, and a reactivated company does not enroll anyone again.

For tax, a final company with no row starts as `COMPANY_RATE`. The exception is an employee who moves entirely to new companies: the new rows copy the tax mode and amount from the company they left (the lowest `company_id` if there were several). A custom amount is copied only when there is one new company.

A loan or bond stays with its company. The save message names which company now deducts the contributions, and warns when a removed company still has a balance or a bond to return. A Supervisor sees names only for companies they are assigned to.

Accounts with the `ADMIN` or `SUPERVISOR` role get no settings, because payroll pays only the `EMPLOYEE` role.

**Key invariants**:
- `PayrollCalculator` stays the only place pay is computed. It reads settings from `PayrollRules`, in the same way as loans, and no longer reads `HasSss` or the other benefit fields.
- A missing settings row is a problem on the payroll row and never a zero (AC-11).
- Saving settings, changing a loan's status, returning a bond, and approving payroll all use a serializable transaction (the database treats overlapping saves as if they ran one at a time).
- Approval reads settings, loans, rates, and first cutoff taxable pay again inside its own transaction, on the same `PayrollDbContext`, and computes again. If any row differs, it saves nothing and returns `Conflict`.
- The one company check runs only when a contribution changes from `NOT_ENROLLED` to another mode.
- Several notes on one payroll row are joined, so "no attendance imported" is not lost.
- A bond in an approved but unreleased payroll cannot be returned or cancelled until that payroll is released or reopened. This is the existing loan rule.
- Net pay below zero still blocks approval (exists).

**Second cutoff tax** (only when the schedule is `SECOND_CUTOFF`):

| Situation | What happens |
|---|---|
| Saving this schedule | A warning asks for confirmation: "Tax for the whole month will be taken on the second cutoff, so that payday will be lower. Anyone who leaves before then will not be taxed automatically. Check this with your accountant." |
| First cutoff is open and has attendance or a saved payroll | Every second cutoff row shows the problem "approve the first cutoff first". Tax shows as "Pending", and approval is refused |
| First cutoff has no attendance and no payroll, such as a new company | First cutoff taxable is 0. The sheet shows a warning, and approval is allowed after confirming |
| First cutoff is approved, but `taxable_income` is null | Approval stops with a message. A new schedule starts on the 1st of a month, so this should not happen in normal use |
| Reopening the first cutoff after the second is approved or released | Refused |
| Approving the first cutoff after the second is approved | Refused. Reopen the second first |
| Approving the first cutoff after the second is released | Allowed after a warning that its tax will not be collected |
| Someone leaves, or has no pay, before the second cutoff | Listed in the uncollected tax warning. The Supervisor can keep the person active until the second cutoff is approved, or settle the tax outside the app |

Warnings are a list on `PayrollSheet`. The confirmed list is saved in the approval's audit entry.

**Security model**:
- Reads and writes need `Permission.ManageDeductions` for the company, checked on every call by `AuthorizationService`. Admins do not have it.
- Admins can still create and reassign employees. The default settings are written by the system in that case, with the Admin recorded in the audit entry.
- The message for a second enrollment says "This is already deducted by another company" and does not name it, so a Supervisor does not learn about companies they cannot open.
- These are pay records of named people. Audit entries hold amounts and employee codes only, never government ID numbers.

**UI surface**:
- **Payroll & Deductions tab**: add a "Contributions and tax" card (four rows: name, dropdown, custom amount, amount this cutoff, employer share, with one Save button) and a "Loans and cash bond" card (table and an Add button that opens `ManageDeductionModal` with the employee already chosen). Company categories sit below as a view only list. The current earnings, deductions, and history cards stay. The settings can be edited even when the employee has no payroll yet. The tab scrolls.
- The amount box is enabled only for `Custom amount`. When payroll cannot load, the settings can still be edited and the amount columns show "Not available".
- While saving, the controls are disabled. On a conflict, nothing is saved and the tab offers to reload.
- **Employee and user account forms**: remove the Statutory Benefits section. The employee form shows one line instead: "Deductions follow the company rates. Change them in Payroll & Deductions."
- **Payroll Configuration, Tax tab**: add a Deduct dropdown (`Every payroll`, `Second cutoff only`) with its start date, like the one on Contributions, and the confirmation warning.
- **Payroll Processing**: show the sheet warnings above the table, and repeat them in the approval confirmation.
- **Loans window** (`LoansModal`): add bonds and `Record return`. It lists by the loan's own company, so people who have left that company still appear.
- **Deductions page, CSV, and payslip**: a cash bond counts under Other Deductions in the summary. The payslip shows its own name.
- Follow `docs/DESIGN.md`, `AppTheme`, and the existing `UiKit` controls. Every dropdown and amount box needs an accessible name and a sensible tab order.

**Critical test scenarios**:
- Company rate: an employee on defaults gets the rate table's employee and employer shares, verifies **AC-1**, **AC-2**
- Old zero bug: a setting carried over from ticked with `0.00` deducts the company rate, verifies **AC-2**, **AC-14**
- Custom amount: the employee share changes, the employer share does not, and both cutoffs add up to the monthly amount, verifies **AC-2**, **AC-3**
- Tax modes: table, custom, and exempt each give the expected tax, verifies **AC-4**
- Second cutoff tax: two unequal cutoffs give the tax of the whole month; approving the second first is refused; reopening the first is refused while the second is approved; a company with no first cutoff can still approve, verifies **AC-10**
- Uncollected tax: a person who resigns after the first cutoff appears in the warning with the right amount, verifies **AC-16**
- No pay: an employee hired in the second cutoff does not block approval of the first, verifies **AC-2**
- Stale approval: a bond returned while payroll is being approved makes one of the two fail, verifies **AC-15**
- Two companies: a second SSS enrollment is refused, and two saves at the same moment cannot both succeed, verifies **AC-5**
- Loan in two companies: only the owning company deducts it in the same cutoff, verifies **AC-6**
- Bond: it stops at the target, is returned once, and is refused while booked in an approved payroll, verifies **AC-7**
- Company changes: a full move from A to B keeps the custom amount; adding A back does not enroll twice; SSS in A and PhilHealth in B both survive removing A; deactivating the enrolled company moves the enrollment, verifies **AC-11**, **AC-17**
- Missing settings: the row shows a problem and approval is refused, verifies **AC-11**
- Permission: an Admin and a Supervisor of another company are refused, verifies **AC-12**
- Frozen pay: approved and released totals are the same before and after the upgrade, verifies **AC-13**

## Build plan

No build approach is recorded for this project, so this plan uses thin slices that each work from database to screen (Tracer Bullet).

**Slice 1: settings drive SSS, PhilHealth, Pag-IBIG, and tax**
1. Add one EF Core migration for the whole data model, with the data carry over from *Migration plan*. Update the entities, `PayrollDbContext`, `docs/payroll_schema_v4.sql`, and add `docs/migrations/v12_to_v13_employee_deductions.sql` with a matching review script, satisfies **AC-13**, **AC-14** *(built and tested on a local PostgreSQL copy of the schema; tested on a copy of the live database; not applied to live yet)*
2. Add settings to `PayrollRules`, read them in `GetPayrollRulesAsync`, and make `PayrollCalculator` use them. Report missing settings as a row problem, satisfies **AC-1**, **AC-2**, **AC-4**, **AC-11** *(built 2026-12-28)*
3. Write *Rules when companies change* as one shared method. Call it from `EmployeeService` (create, update, reassign), `EmployeeRepository`, `CompanyService` (deactivate, reactivate), and `DatabaseSeeder`, satisfies **AC-1**, **AC-5**, **AC-11**, **AC-17** *(built 2026-12-28)*
4. Add `EmployeeDeductionSettingsService` with validation, the one company check, conflict handling, and audit, satisfies **AC-3**, **AC-5**, **AC-12** *(built 2026-12-28)*
5. Add the "Contributions and tax" card to the tab, satisfies **AC-1**, **AC-3**, **AC-9** *(built 2026-12-28)*
6. Remove Statutory Benefits from both forms, the validators, and the DTOs. Remove the estimate fields from `GetProfileAsync` and the unused `EmployeeDirectoryService` benefit helpers. Update the tests that cover them, satisfies **AC-8** *(built 2026-12-28)*

**Slice 2: loans and cash bond**

7. Save and filter loans by `company_id` in `LoanService` and `GetPayrollRulesAsync`. Make `SetStatusAsync` serializable, and make approval compute again inside its transaction, satisfies **AC-6**, **AC-12**, **AC-15** *(built 2026-12-28)*
8. Add the `CASH_BOND` type and `ReturnBondAsync`. Map it to Other Deductions in summaries, satisfies **AC-7**, **AC-8** *(built 2026-12-28)*
9. Add the "Loans and cash bond" card and the view only categories list to the tab, and add bonds to `LoansModal` and `ManageDeductionModal`, satisfies **AC-6**, **AC-7**, **AC-8**, **AC-9** *(built 2026-12-28)*

**Slice 3: tax schedule**

10. Save `taxable_income` at approval, compute the second cutoff tax, and add the guards from *Second cutoff tax*, satisfies **AC-10**, **AC-13** *(built 2026-12-28)*
11. Add warnings to `PayrollSheet`, the payroll screen, and the approval confirmation, satisfies **AC-16** *(built 2026-12-28)*
12. Add the schedule dropdown and its warning to the Tax tab, satisfies **AC-10** *(built 2026-12-28)*

**Finish**

13. Cover the critical scenarios with xUnit tests. Compare a payroll before and after the upgrade on a copy of the live database, satisfies **AC-13**, **AC-14** *(built 2026-12-28; compared on a copy of the live database with sample attendance, because live has no attendance yet)*

## Migration plan

**Strategy**: add the new structure first, carry over the data, and drop `employee_benefits` in a later release.

**Before the upgrade**: approve any past cutoff that was already paid. Open cutoffs are recomputed with the new rules, including old ones.

**Data carry over**, for each regular employee and each company they are linked to:

| Old value | New setting | Effect on open payrolls |
|---|---|---|
| Benefit unticked (SSS, PhilHealth, Pag-IBIG) | `NOT_ENROLLED` | None |
| Benefit ticked, amount 0 | `COMPANY_RATE` | The deduction starts |
| Benefit ticked, amount above 0 | `CUSTOM`, same amount | None |
| Tax unticked, or ticked with 0 | `COMPANY_RATE` (Tax table) | None |
| Tax ticked, amount above 0, one active company | `CUSTOM`, same amount | Tax changes from the table to the typed amount |
| Tax ticked, amount above 0, several active companies | `COMPANY_RATE`, listed for review so the amount is not charged by each company | None |
| No `employee_benefits` row | `NOT_ENROLLED` for the three contributions, `COMPANY_RATE` for tax | None |
| `CashBond` or `Others` amount | Not carried over (it was never deducted, and has no target or name) | None |

- An employee enrolled in several companies keeps every enrollment, so nobody is dropped by a guess. The review script lists them, and the payroll row shows a note (not a block) until only one company is left.
- `employee_deductions.company_id` comes from the first deduction period's company. If that period is shared, use the company of the latest booked payroll, then the lowest linked `company_id`. A row with no match stays null, is not deducted, and is listed for review.
- The review script lists: deductions that will start, custom tax amounts, employees enrolled in several companies, old `CashBond` and `Others` amounts, loans without a company, and every loan of an employee in several companies with the company it was given. Payroll should confirm those loans before the upgrade, because the other company stops deducting them.

**Phases**:
1. Back up the database, run the review script, and settle the list with payroll.
2. Close the app on every computer, run the migration, and install the new version everywhere. The old version writes to `employee_benefits`, which the new version ignores.
3. After one full month of payrolls, drop `employee_benefits` in a separate migration.

**Rollback**: before the first approval on the new version, reinstall the old version and restore the backup. After that, fix forward, because approved payrolls and bonds depend on the new columns.

**Risks**: some employees will see SSS, PhilHealth, or Pag-IBIG deducted for the first time. Tell them before the first payroll.

## Consequences

**Positive**:
- The rates in Payroll Configuration finally decide what employees pay.
- A loan can no longer be deducted by two companies in the same cutoff.
- Either answer on contributions for people in two companies fits this data model.

**Negative / tradeoffs**:
- Net pay drops for employees who were ticked with a zero amount.
- Admins lose the benefit fields on the form. Only Supervisors can change deductions.
- All computers must be upgraded together.
- With tax on the second cutoff, the first cutoff must be approved first, and tax for people who leave early is only a warning, not a deduction.

**Neutral**:
- Cash bond returns are recorded but not paid through payroll, because payroll skips people who have left.
- Settings have no start date. The audit log is the history.

## Follow-up

- [ ] Confirm with the accountant that one company should deduct and remit SSS, PhilHealth, and Pag-IBIG for a person who works in two companies. If both should, remove the check in AC-5 and rule 2, and keep the table as is.
- [ ] Confirm with the accountant the custom employee share for SSS, PhilHealth, and Pag-IBIG, since the employer share stays on the table rate.
- [ ] Confirm the second cutoff tax method with the accountant. It doubles the twice a month table instead of using a separate monthly table.
- [ ] Confirm with the accountant whether contributions skipped for a cutoff with no pay should be collected later. This spec only skips them.
- [ ] A loan, bond, or company deduction can still make net pay negative when someone has no pay, which blocks approval as it does today. Pausing the loan solves it for now.
- [ ] Decide later on: a first cutoff only tax schedule, changing a loan's amount per payroll, starting a loan in any future cutoff, and paying a bond return through payroll. FR-DED-012, FR-DED-013, and FR-DED-015 ask for the first three.
