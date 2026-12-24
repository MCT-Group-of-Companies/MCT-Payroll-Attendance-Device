# 0006. Rationale: Daily pay and configurable shifts

## Context

Payroll Configuration, built under [spec 0005](../0005-company-payroll-configuration-and-runs/index.md), asks for more than the owner needs. It splits salary and schedule into two tabs, supports monthly pay that nobody uses, asks for a start date on every save, and has payday options the companies do not need.

It is also too limited in one place. Each company has a single set of shift times, but some companies run more than one shift. Everyone outside the main shift gets wrong late, undertime, and overtime minutes.

Three things make this more than a screen change:
- Approved pay must never change, and today the start date is what protects it. The date box can go, but the date itself still matters.
- Shift hours decide the hourly rate, and that rate drives overtime, late, undertime, and night pay.
- The live database already holds employees marked as monthly, and allowances limited to monthly or daily staff.

Decisions from the owner:
- Pay stays twice a month. Only the payday fields go.
- A change applies to the current cutoff if it is not approved, and the date box is removed from every tab.
- Numbers saved as monthly are already daily rates.
- Each employee has one assigned shift, and hours per day come from that shift.
- Changing a shift recalculates days in cutoffs that are not approved.
- A shift with employees cannot be removed.
- People who get a limited allowance or deduction now keep it.

## Options considered

### Option 1: Shift table with a shift per employee, and start dates worked out by the app

Shifts are rows owned by a company, and each employee points to one. Rules stay dated in the database, but the service picks the date.

**Pros**:
- Approved pay stays protected with nothing for the user to choose.
- Any number of shifts, and the database refuses one from another company.
- Reuses the dated rules and locking already built.

**Cons**:
- Needs a database update and recalculation code.
- A rate cannot be entered ahead of time.
- Does not handle people who rotate shifts.

### Option 2: Numbered shift settings and no stored dates

Keep shifts as extra keys in `payroll_settings` (such as `shift_2_start`), and store only one current value for each rule.

**Pros**:
- Little or no database change.
- The simplest code for saving rules.

**Cons**:
- An older open or reopened payroll would be computed with today's rules.
- The database cannot check that an employee's shift exists or belongs to the company.
- Removing or renaming a shift is awkward.

### Option 3: Shift roster per employee per day

A planner screen where each day has its own shift.

**Pros**:
- Handles rotating shifts and one day swaps.

**Cons**:
- Needs a new screen and regular data entry for every employee.
- More than the owner asked for.

## Rationale

Option 1 removes the box the owner disliked without removing the protection behind it. Option 2 looks simpler, but it breaks the main promise of spec 0005: a payroll that is opened again must still use the rules of its time. Option 3 solves a problem nobody has reported yet, and Option 1 can grow into it, because each attendance day already keeps its own working minutes.

Smaller choices made while writing:
- **Shifts are not dated.** Attendance results are saved per day, so past days do not need the old shift. Each day stores only `scheduled_minutes`, which pay needs. The runner up was dated shifts, which would bring back the start date problem.
- **Cutoff day and contribution schedule start on the 1st.** Starting them in the middle of a month could split a cutoff, or deduct a monthly contribution twice or not at all. Spec 0005 already has this rule. The runner up was one rule for every field.
- **A save replaces later dated versions.** Without a date box, a user could not see or fix a hidden future change that would quietly undo what they just saved.
- **The save is refused if the start date moved.** The runner up was to save with the new date and report it, but the user confirmed a different date.
- **A separate `IShiftService`.** `PayrollConfigurationService` is already large, and shifts are also needed by the employee screens under a different permission.
- **Old days keep their old hours per day.** Filling `scheduled_minutes` from the old setting, not from Shift 1, means the update itself does not change the hourly rate of days already recorded.
