# 0006. Daily pay and configurable shifts

**Date**: 2026-12-23
**Status**: In Progress

## Summary

Payroll Configuration becomes simpler. Salary and Schedule become one tab, all pay is daily, and saving a change no longer asks for a start date. The payday delay fields and the Friday option are removed, while pay stays twice a month. Each company can now have as many shifts as it needs (Shift 1, Shift 2, and so on), and each employee is assigned to one. For building, this means one database update (v10), a new shift list, and changes to how attendance and hourly pay are worked out.

This changes parts of [spec 0005](../0005-company-payroll-configuration-and-runs/index.md). Everything in 0005 that is not mentioned here stays the same. See *What this changes in spec 0005* below.

See [rationale.md](rationale.md) for context, options considered, and reasoning.

## Requirements

**User stories**:
- As a Supervisor, I want salary and schedule rules on one tab so that I set them in one place.
- As a Supervisor, I want to save a rule without choosing a date so that saving is simple and approved pay is still safe.
- As a Supervisor, I want to add and edit shifts so that late, undertime, and overtime follow the hours each employee really works.

**Acceptance criteria**:
- **AC-1**: Payroll Configuration has one "Salary & Schedule" tab in place of "Salary" and "Schedule". It holds exactly two fields: "Working days per month (for contributions)" and "First cutoff ends on day". There are 8 tabs in total.
- **AC-2**: Every employee is paid by daily rate. No screen offers or shows a monthly salary type, and the database accepts only `DAILY`. Existing monthly employees keep the same number, now read as a daily rate.
- **AC-3**: No configuration tab or window asks for a start date. "Ends on (optional)" stays for allowances and deductions.
- **AC-4**: A saved change starts on the first day of the current cutoff. If that cutoff is approved or released, it starts at the next cutoff that is not. The screen names the date before and after saving.
- **AC-5**: The cutoff day and the contribution schedule start on the 1st of a month: this month if today is in the first cutoff and no payroll from this month onward is approved, otherwise the next month from which none is approved.
- **AC-6**: The amounts, lines, labels, and payday of approved and released payrolls never change because of this feature, its database update, or later edits.
- **AC-7**: "First cutoff: days until payday", "Second cutoff: days until payday", and "Move weekend paydays to Friday" are gone. The payday of an open cutoff is its last day. Pay stays twice a month.
- **AC-8**: On the Attendance tab, a Supervisor can add, edit, and remove shifts and choose the default. Each shift has a name, start, end, break start, and break length. A shift can end the next morning.
- **AC-9**: Every active employee has one shift from their own company, chosen in the employee window. New employees start on the default shift, and so does an employee moved to another company.
- **AC-10**: A shift that has employees cannot be removed, and the message names them. The default shift cannot be removed until another shift is made the default, so a company always has at least one.
- **AC-11**: Late, undertime, overtime, half days, and night minutes use the employee's own shift, for file imports and for corrections.
- **AC-12**: The hourly rate is the daily rate ÷ the working hours of the shift used that day (shift length less break). "Working hours per day" is no longer a setting.
- **AC-13**: Changing a shift's hours, or an employee's shift, recalculates that employee's recorded days in cutoffs that are not approved. Days in approved or released cutoffs do not change.
- **AC-14**: The update gives each company a "Shift 1" made from its current shift times, sets it as the default, and assigns every employee of that company to it.
- **AC-15**: Allowances and deductions limited to monthly or daily staff become "Selected employees", filled with the people who get them now. Only "All employees" and "Selected employees" can be chosen afterwards.
- **AC-16**: Only the company's Supervisor can change its shifts and rules. An Admin can see shift names and hours only to assign an employee. All shift, assignment, and recalculation changes are written to `audit_logs`.

## Decision

**Chosen option**: Option 1: Shift table with a shift per employee, and start dates worked out by the app

Store shifts per company, assign one to each employee, keep dated rules in the database, and let the service choose the start date instead of the user.

**Implementation skills**: `mct-design-engineer` (local, `.agents/skills/mct-design-engineer/`) · `winforms-visual-qa` (local, `.agents/skills/winforms-visual-qa/`)

## Feature design

### Data model

```mermaid
erDiagram
    companies ||--|{ shifts : "has"
    shifts ||--o{ employees : "is worked by"
    employees ||--o{ attendance : "records"
```

**`shifts`** (new):

| Column | Type | Rules |
|---|---|---|
| `shift_id` | bigint identity | Primary key |
| `company_id` | bigint, required | Belongs to `companies`, deleted with it |
| `shift_name` | varchar(50), required | Unique per company, ignoring upper and lower case |
| `start_minute`, `end_minute`, `break_start_minute` | integer, required | Minutes after midnight, 0 to 1439 |
| `break_minutes` | integer, required | 0 to 180; 0 means no unpaid break |
| `is_default` | boolean, required | At most one default per company (partial unique index) |
| `created_at`, `updated_at` | timestamptz | Same trigger as other tables |

Also add a unique key on (`company_id`, `shift_id`), and row level security with no policies, like the other tables.

**Changed tables**:

| Table | Change |
|---|---|
| `employees` | Add `shift_id`, nullable. Foreign key (`company_id`, `shift_id`) to `shifts`, so a shift from another company is refused. No action on delete |
| `attendance` | Add `scheduled_minutes` integer, required, default 480, from 60 to 1440 (the old hours setting allowed up to 24). The working minutes of the shift used for that day |
| `employee_salaries` | `salary_type` accepts only `DAILY`, which is also the default. `basic_salary` is the daily rate |
| `payroll_item_rules` | `eligibility` accepts only `ALL` and `SELECTED` |
| `payroll_settings` | No structure change. Rows for removed keys stay but are not read |

`shift_id` is nullable because Admins, Supervisors, and people without a company have none. The service requires it for an active employee in a company. If one is ever missing, the app uses the company's default shift.

**Settings removed from the catalog**: `hours_per_day`, `first_pay_delay_days`, `second_pay_delay_days`, `move_weekend_pay_to_friday`, `shift_start`, `shift_end`, `break_start`, `break_minutes`. `SettingSection.Schedule` merges into `SettingSection.Salary`.

### API surface

These are in process C# calls. Each takes the session token and company id, and returns `ServiceResult<T>`.

| Call | Key inputs | Returns | Permission | Main errors |
|---|---|---|---|---|
| `IShiftService.ListAsync` (new) | none | Shifts with working minutes, default flag, and employee count | `ManageConfiguration` | Not allowed |
| `IShiftService.ListOptionsAsync` (new) | none | Id, name, hours, default flag | `ManageEmployees` | Not allowed |
| `IShiftService.SaveAsync` (new) | Shift id (empty to add), name, times, break | Shift id, days recalculated, days still unconfirmed | `ManageConfiguration` | Invalid times, name already used, not in this company |
| `IShiftService.SetDefaultAsync` (new) | Shift id | Done | `ManageConfiguration` | Not in this company |
| `IShiftService.RemoveAsync` (new) | Shift id | Done | `ManageConfiguration` | Has employees (named), is the default |
| `IEmployeeService.CreateAsync`, `UpdateAsync` | Add shift id, drop salary type | Employee, days recalculated | `ManageEmployees` | Shift not in the employee's company |
| `IEmployeeService.ReassignCompanyAsync` | No change | Employee on the new company's default shift | `ReassignEmployees` | No change |
| `SaveSettingsAsync`, `SaveItemAsync`, `SaveContributionFrequencyAsync`, `SaveContributionRatesAsync`, `SaveTaxBracketsAsync` | Drop the start date | The start date used (for settings, one per changed key) | `ManageConfiguration` | Value out of range, name already used |
| `GetSettingsAsync`, `ListItemsAsync`, `GetGovernmentRatesAsync` | No change | Add the date a save made now would start on | `ManageConfiguration` | No change |

**Start date rules** (one shared helper, used by every save):
- **Normal rules** (settings, allowances, deductions, contribution rates, tax): start with the current cutoff and move forward until one is not approved or released.
- **Month rules** (cutoff day, contribution schedule): apply AC-5.
- The service works out the date again when saving. If it differs from the date shown when the user confirmed (the payroll was approved in between), nothing is saved and the screen reloads with the new date. Pass the shown date as `expectedStart` for this check only.
- Saving replaces any later dated version of the same key, item, or rate table, so what the user sees is what applies. The replaced values go to the audit log.
- Forms show the values in effect on the date a save would start. When that date is in the future, a note says when it starts and what applies until then.
- For an allowance or deduction, "Ends on" cannot be before the start date.

### Value sourcing

| Action | Value | Source |
|---|---|---|
| Compute pay | Daily rate | `employee_salaries.basic_salary` |
| Compute pay | Hourly rate for a day | Daily rate ÷ (`attendance.scheduled_minutes` ÷ 60), unrounded, for each day |
| Compute pay | Basic pay | Daily rate × days worked outside rest days |
| Compute pay | Monthly salary for the contribution tables | Daily rate × `working_days_per_month` |
| Find a cutoff | Start and end | `first_cutoff_end_day` in effect on the 1st of the month |
| Find a cutoff | Payday | Last day of the cutoff if open; `payroll_periods.pay_date` if approved or released |
| Import or correct a day | Shift times | The employee's `shift_id`, or the company default if empty |
| Import or correct a day | `scheduled_minutes` | Shift end less start less break; the end is the next day when it is not later than the start |
| Import or correct a day | Night hours | `night_start` and `night_end` for that cutoff, as today |
| Recalculate days | Punches | `attendance.am_in`, `am_out`, `pm_in`, `pm_out` |
| Recalculate days | Which days are open | Dates outside `PayrollPeriodStore.LockedRangesAsync` |
| Save any rule | Start date | The start date rules above |
| Any action | Today | The clock of the computer running the app (`TimeProvider`) |
| Remove a shift | Names in the message | `employees` with that `shift_id`, active or not; first 5 names, then a count |
| Create a company | First shift | "Shift 1", 8:00 AM to 5:00 PM, break 12:00 PM for 60 minutes, default |

### Recalculating attendance

Runs in the same transaction as the shift or employee save:
1. Take the affected employees' days that are not in a locked range.
2. Skip projected days and days with no punches, which keep their status and values. Set only their `scheduled_minutes`.
3. Leave `UNCONFIRMED` days unconfirmed, since a person must correct them. Set only their `scheduled_minutes`.
4. For all other days, run `PunchMetrics.Compute` with the new shift and save the result.
5. Write one audit entry with the shift, the employees, and the number of days changed.

Renaming a shift or changing the default does not recalculate anything. Manual payroll edits (overtime pay, attendance deduction) are kept, because the Supervisor typed them.

### Screens

- **Salary & Schedule**: the two fields in AC-1, with "Save Changes".
- **Attendance**: a Shifts card on top (Name, Hours, Break, Working hours, Employees, Default, Edit, Remove, and "+ Add Shift"), then the overtime, grace period, late, and undertime fields. When no shift name is typed, suggest the next free "Shift N".
- **Shift window**: name, start, end, break start, break length, and the working hours, updated as the user types. Show "ends the next day" when it does.
- **Employee window**: replace the Salary Type list with a Shift list. The amount field is labelled "Daily rate (PHP)", with a daily sized example.
- **Save message**: "Saved. Applies from Dec 16, 2026." When keys start on different dates, list each one. After a recalculation, add how many days changed and how many still need correcting.
- **Reword**: remove "monthly salary" and "Basic Pay (semi-monthly)" for open payrolls. Keep "Monthly salary from" in the SSS, PhilHealth, and Pag-IBIG tables, since those tables use a monthly amount.
- Use `docs/DESIGN.md` and `Configuration/AppTheme.cs`, including the existing loading, empty, and error states.

### Key invariants

- A shift's end differs from its start. The full shift is at most 18 hours, and its working time is at least 60 minutes.
- A break, if there is one, sits fully inside the shift.
- Each company has exactly one default shift. The database allows at most one, and the service makes sure there is always one.
- Adding a company also adds its Shift 1 in the same transaction, wherever a company is created (`CompanyService`, `DatabaseSeeder`, `EmployeeRepository`).
- Deleting a company clears its employees' `shift_id` first, then deletes its shifts.
- Shift changes, assignments, and recalculations use a serializable transaction (the database behaves as if changes happen one at a time). When two people collide, one gets a message to try again and nothing is half saved.
- Each attendance day keeps its own `scheduled_minutes`, so reopening an old payroll uses the hours that applied then.

### Security model

- `AuthorizationService` checks the live session, role, and company on each call, as in [spec 0003](../0003-role-based-authorization/index.md).
- `ListOptionsAsync` is the only part an Admin can read. It returns no pay rules.
- Daily rates are personal and financial data. `audit_logs` can only be added to.

### Critical test scenarios

- Happy path: two employees on different shifts with the same punches get different late, overtime, and hourly pay, verifies **AC-8**, **AC-9**, **AC-11**, **AC-12**
- Night shift: 10:00 PM to 6:00 AM gives the right working hours and night minutes, verifies **AC-8**, **AC-11**
- Start date: with the current cutoff approved, a save starts at the next open cutoff; a cutoff day change starts on the 1st, verifies **AC-4**, **AC-5**
- Approved in between: the payroll is approved after the user sees the date, and the save is refused, verifies **AC-4**
- Frozen pay: change a shift, an assignment, and every rule; approved payrolls stay the same, and still do after a reopen for the days' working hours, verifies **AC-6**, **AC-13**
- Recalculation: open days change, while unconfirmed days and days without punches keep their status, verifies **AC-13**
- Removal: a shift with employees, and the default shift, are refused, verifies **AC-10**
- Permission: an Admin cannot change a shift, and a shift from another company cannot be assigned, verifies **AC-9**, **AC-16**
- Database update: run v10 on a copy of v9 with mixed salary types and limited items, verifies **AC-2**, **AC-6**, **AC-14**, **AC-15**

### What this changes in spec 0005

| Spec 0005 | Now |
|---|---|
| AC-4 (the user picks a start date) | The app picks it: AC-4 and AC-5 here |
| Daily rate, basic pay, and advance pay for monthly staff | Removed: AC-2 |
| "Working hours per day" and one set of shift times per company | Replaced by shifts: AC-8 to AC-12 |
| Payday settings | Removed: AC-7 |
| "Changing the shift times does not update days already imported" | Reversed for open cutoffs: AC-13 |
| Nine configuration tabs | Eight: AC-1 |

## Build plan

No build approach is recorded for this project, so this order uses end to end slices, each working from database to screen.

1. [x] Write `docs/migrations/v9_to_v10_daily_pay_and_shifts.sql`, the matching EF Core migration, entities, and model rules, satisfies **AC-2**, **AC-9**, **AC-14**, **AC-15**
2. [x] Test the script on a temporary PostgreSQL holding v9 data, and run it twice to prove it is safe to repeat, satisfies **AC-2**, **AC-6**, **AC-14**, **AC-15**
3. [x] Daily pay only: `PayrollCalculator`, `PayrollRunService`, employee service, seed code, employee windows, profiles, payslips, and item eligibility, satisfies **AC-2**, **AC-15**
4. [x] Shared start date helper, save calls without a date, replacing later versions, and the start dates returned to the screen, satisfies **AC-3**, **AC-4**, **AC-5**, **AC-6**
5. [x] Merged Salary & Schedule tab, date boxes removed from every tab and from the allowance and deduction window, and payday set to the cutoff's last day, satisfies **AC-1**, **AC-3**, **AC-4**, **AC-7**
6. [x] `IShiftService` with checks, permissions, audit, and Shift 1 for new companies, satisfies **AC-8**, **AC-10**, **AC-16**
7. [x] `PunchMetrics.Compute` takes a shift; imports and corrections use the employee's shift and save `scheduled_minutes`; hourly pay is worked out per day, satisfies **AC-11**, **AC-12**
8. [x] Shift assignment in the employee service, company move, and company delete, satisfies **AC-9**, **AC-16**
9. [x] Recalculation of open days, satisfies **AC-6**, **AC-13**, **AC-16**
10. [x] Shifts card, shift window, and shift list in the employee window, satisfies **AC-8**, **AC-9**, **AC-10**, **AC-13**
11. [x] Remove `ImportAttendanceModal`, `ShiftScheduleConfig`, and the metric code in `AttendanceCsvImportService`, which hold fixed shift times and are no longer opened by any screen. Keep `ParseCsvLine` and the sample file, satisfies **AC-11**
12. [x] Tests for the scenarios above, and updates to existing tests that use monthly pay or start dates, satisfies **AC-1** to **AC-16**
13. [ ] Follow the migration plan on the live database, satisfies **AC-2**, **AC-14**, **AC-15**

## Migration plan

**Strategy**: one update with the app closed. The old app saves `MONTHLY` and does not know about shifts, so old and new versions must not run together.

**What the v10 script does**, in one transaction:
1. Stop with a clear message if a company's current shift start and end are the same time.
2. Create `shifts`, and add one default "Shift 1" per company from the settings in effect today (company value, then shared value, then the app default). If the break does not fit inside the shift, set it to 0 minutes and list the company.
3. Add `employees.shift_id`, and assign every `EMPLOYEE` with a company to its Shift 1.
4. Add `attendance.scheduled_minutes`, filled from the `hours_per_day` in effect on each date, so the hourly rate of days already recorded does not change.
5. Change `MONTHLY` and `DAILY` item rules to `SELECTED`, and fill in the matching employees of that company. **This must run before step 6**, which removes the information it needs.
6. Record each `MONTHLY` employee in `audit_logs` (old type and amount), then set the type to `DAILY`. The number does not change.
7. Tighten the allowed values for `salary_type` and `eligibility`.

**Phases**:
1. Run the check queries on the live database (read only) and review the lists below with the owner.
2. Back up the live database and close the app on every computer.
3. Run v10, then install and open the new app.
4. Open the current cutoff and compare each employee's pay with what is expected before approving anything.

**Review before running**:
- Every employee now marked monthly, with the number saved. **Any number that is really a monthly salary must be corrected first.** A saved 25,000 would otherwise become 25,000 a day.
- Companies where `hours_per_day` differs from the shift's working hours. Their hourly rate changes for days recorded after the update.
- Future dated shift time changes. They are not carried over and must be entered again.

**Rollback**: restore the backup and open the old app. Changes made after the update are lost, so finish the checks in phase 4 before regular use.

**Risks**: monthly amounts read as daily (caught by the review), and an old copy of the app left open (it gets errors when saving an employee with a monthly salary).

## Consequences

**Positive**:
- Fewer fields and no dates to choose, with approved pay still protected.
- Companies with day and night shifts get correct late, overtime, and night pay.
- There is one way to pay people, so the pay calculation is simpler.

**Negative / tradeoffs**:
- New SSS, PhilHealth, Pag-IBIG, or tax rates cannot be entered ahead of time. They must be saved during the cutoff they start in, or right after the one before it is approved.
- A change made late in a cutoff applies to that whole cutoff, including days already worked.
- One shift per employee. People who rotate shifts need their shift changed each time, and that recalculates all their open days, including days worked on the old shift.
- An employee added later must be added by hand to items limited to selected employees.

**Neutral**:
- Unused setting rows stay in `payroll_settings` as history.
- Payslips for payrolls approved before the update still show their old labels.

## Follow-up

- [ ] Owner: confirm that every salary saved as monthly today is really a daily rate, before the live update.
- [ ] If rotating shifts become common, design a shift for a single day or a roster.
- [ ] Changing the night hours in Premium Pay still does not recalculate days already imported. Consider using the same recalculation.

## Rationale

Reasoning and options: see [rationale.md](rationale.md).
