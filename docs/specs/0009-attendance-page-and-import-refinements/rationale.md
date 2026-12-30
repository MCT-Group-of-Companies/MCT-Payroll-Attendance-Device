# 0009. Attendance page Supabase display and company scoped import refinements (Rationale)

## Context

After building Spec 0008 (Attendance and timekeeping import, cleaning, projected days, and adjustments) and testing the first pass of Spec 0009 against the rendered WinForms Attendance page, live testing revealed two waves of usability, validation, and data display gaps:

**Initial pass gaps (resolved in Tasks 1 to 4)**:
1. **Synthetic empty rows on Daily Attendance**: `AttendanceTimekeepingControl` passed `includeUnconfirmed: true`, injecting virtual `Unconfirmed working day` rows when Supabase `attendance` had no saved records.
2. **Cross company noise and loose name matching**: Shared biometric Card Report workbooks staged other companies' rows as `ERROR` and fell back to `WARNING_NAME_MATCH` instead of matching strictly by active company `employee_code`.
3. **Shift neutral punch labels**: Biometric Card Reports use `1st Timezone` and `2nd Timezone` rather than `AM` and `PM`, which fits both Morning and Night shifts.

**Live review gaps addressed by this in place update (Tasks 5 to 8)**:
4. **Overcrowded per day Import and Clean table**: Showing one row per employee per day with 12 columns repeated each employee's `Total Present` and `Total Absent` on every day row and made multi week imports slow to scan. Supervisors want one clean summary row per employee (`EMPLOYEE`, `TOTAL PRESENT`, `TOTAL ABSENT`, `STATUS`, `CLEAN`) and a click on the employee to inspect and edit all of their daily punches (`1st Timezone`, `2nd Timezone`, `OT`, `Late`, `Overtime`, `Undertime`).
5. **Broken row action buttons**: Clicking `Edit` in Import and Clean (as well as `Adjust`, `Download Original`, and `Void` across the other Attendance tabs) did nothing because `AttendanceTimekeepingControl` subscribed to `AntdUI.Table.CellClick` instead of `AntdUI.Table.CellButtonClick`, which is the event AntdUI fires for `AntdUI.CellLink` cells.
6. **Blocking hire date check on import**: `ValidateStagedRows` flagged any attendance date before `employees.date_hired` as a blocking `ERROR` and cleared its preview metrics. In practice, Supervisors enter or adjust hire dates separately and want imported rows before `date_hired` to commit normally without error or warning noise.
7. **No way to remove a mistaken employee from a draft**: When biometric extraction picks up an unwanted employee, Supervisors had to edit and exclude every single daily row one by one instead of removing that employee from the draft batch in one action.
8. **Summary Review clutter and advance attendance discoverability**: `GetAttendanceSummaryAsync` listed every active employee in the company even when they had zero saved attendance for the selected cutoff, making Summary Review appear cluttered with unrecorded or older roster entries instead of only employees with committed or saved attendance. In addition, Supervisors preparing payroll ahead of cutoff end (such as recording day 31 on day 30) needed **Projected Days** reachable directly from **Summary Review** without breaking when Summary Review has zero rows.

## Options considered

### Option 1 (revised): Targeted in place refinement with grouped employee Import and Clean table, `StagedEmployeeAttendanceModal`, `CellButtonClick` fix, and saved only Summary Review

Keep the existing Spec 0008 and Spec 0009 database schema (`v11_to_v12_attendance_import_metrics.sql` with no further migration needed), group **Import and Clean** to one row per employee with a dedicated `StagedEmployeeAttendanceModal` reusing `StagedRowEditorModal` for individual day edits, add `RemoveStagedEmployeeAsync` to delete a mistaken employee's rows from the draft, remove the `date < date_hired` error check from `ValidateStagedRows`, wire `CellButtonClick` across all four Attendance tables, filter `GetAttendanceSummaryAsync` to employees with saved `attendance` rows for the cutoff, and add **Projected Days** to Summary Review backed by `EmployeeService.ListAsync`.

**Pros**:
- Directly resolves every live testing bug and usability gap with zero new database migrations and minimal blast radius on working Spec 0008 infrastructure.
- Keeps the main Import and Clean grid crisp (five columns, one row per employee) while preserving full daily punch inspection and single day editing inside `StagedEmployeeAttendanceModal` -> `StagedRowEditorModal`.
- Fixes all `AntdUI.CellLink` action buttons consistently across Daily Attendance, Import and Clean, Files, and Adjustments by aligning with `CellButtonClick` used on every other page in the app.
- Reuses the existing Projected Attendance and `AttendanceRecalculator` pipeline for advance attendance recording instead of building a second parallel advance recording mechanism.

**Cons**:
- Inspecting daily punches in Import and Clean requires clicking the employee row to open `StagedEmployeeAttendanceModal`.
- Deleting an employee's staged rows on `Remove` is permanent for that draft batch (reversible only by re uploading the retained file).
- Filtering Summary Review to employees with saved attendance means Summary Review no longer lists active employees who have zero saved rows as table rows, creating a distinction from `PayrollRunService.ReleaseAsync` which still checks all active employees before payslip release (mitigated by a non blocking info banner naming active employees with zero saved attendance for that cutoff).

### Option 2: Keep flat per day Import and Clean table with collapsible inline rows and soft exclude on employee removal

Keep one row per day in the main Import and Clean grid (or build custom expandable tree rows inside `AntdUI.Table`), and implement employee removal by marking all rows `EXCLUDED` rather than deleting them from `attendance_imports`.

**Pros**:
- Keeps all daily punches visible without opening a modal and lets Supervisors undo an employee removal from the `Excluded` filter.

**Cons**:
- Custom expandable child rows in `AntdUI.Table` are fragile in WinForms compared to a standard modal grid and still clutter the main screen when expanded.
- Soft excluding a mistaken employee keeps them lingering in draft counts and the `Excluded` filter instead of cleanly removing them from the draft as requested.

### Option 3: Build a separate advance attendance toggle inside Record Attendance and replace older committed rows on every import

Add an advance Present/Absent mode inside `RecordAttendanceModal` that writes actual non projected rows for future dates, and wipe older committed attendance rows for a cutoff whenever a new import is committed.

**Pros**:
- Allows recording future dates without using the Projected Days modal.

**Cons**:
- Writing non projected actual rows for future dates breaks automatic reconciliation (`RECONCILE_PROJECTED`) when real biometric punches arrive later, turning every advance day into a manual conflict.
- Automatically wiping earlier committed attendance rows on a new import risks destroying valid manual adjustments or partial biometric uploads from another department or device.

## Rationale

Option 1 (revised) resolves every live review finding cleanly while preserving the proven Spec 0008 and Spec 0009 foundations. Grouping **Import and Clean** to one row per employee with `StagedEmployeeAttendanceModal` eliminates the horizontal crowding and repeated `Total Present` / `Total Absent` values of the 12 column daily table, while reusing `StagedRowEditorModal` avoids duplicating time validation and conflict controls. Switching all four Attendance grids from `CellClick` to `CellButtonClick` fixes the root cause of unresponsive `AntdUI.CellLink` buttons and matches `EmployeeManagementControl`, `LoanListControl`, `PayrollConfigControl`, `PayrollProcessingControl`, and `SystemAdminControl`.

Removing the `date < date_hired` check in `ValidateStagedRows` matches real world payroll operations where imported punches should not be blocked by hire date metadata, while keeping `AttendanceUnconfirmedHelper.GetScheduledWorkingDays` aware of `date_hired` prevents false absences before an employee started. Deleting a mistaken employee's rows immediately via `RemoveStagedEmployeeAsync` keeps the draft list clean and accurate (`extracted_row_count` updated and audited). Finally, filtering **Summary Review** to employees with saved `attendance` rows gives Supervisors a clean view of committed and projected attendance for the cutoff, while placing **Projected Days** directly on Summary Review (sourced from `EmployeeService.ListAsync`) makes advance attendance recording effortless and keeps automatic reconciliation intact for Payroll Processing.
