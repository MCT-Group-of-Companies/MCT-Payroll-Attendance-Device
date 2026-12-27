# 0009. Attendance page Supabase display and company scoped import refinements (Rationale)

## Context

After building Spec 0008 (Attendance and timekeeping import, cleaning, projected days, and adjustments), live testing against the rendered WinForms Attendance page revealed five usability and data accuracy gaps:

1. **Synthetic empty rows on Daily Attendance**: `AttendanceTimekeepingControl` passed `includeUnconfirmed: true` to `ListDailyAttendanceAsync`, causing `AttendanceUnconfirmedHelper` to inject virtual `Unconfirmed working day` rows into Daily Attendance whenever Supabase `attendance` had no saved records for active employees. Supervisors opening the page expected to see strictly the attendance records persisted in Supabase rather than empty generated placeholders.
2. **Cross company noise during Excel/CSV imports**: Biometric devices at MCT often export a single Card Report workbook covering employees across multiple companies. Spec 0008 staged rows for other companies' employees as `ERROR` rows, forcing Supervisors to manually exclude them before committing.
3. **Loose name matching versus exact Card Report ID matching**: Spec 0008 fell back to `employee_name` matching (`WARNING_NAME_MATCH`) when `ID` did not match `employee_code`, risking accidental mismatches when names differ or collide on biometric exports. The biometric device `ID` is meant to match `employees.employee_code` directly.
4. **Shift neutral punch terminology**: Biometric Card Reports label the two daily punch pairs `1st Timezone` and `2nd Timezone` (plus `Overtime`), whereas the WinForms tables and modals labeled them `AM IN / OUT` and `PM IN / OUT`, which is misleading for Night shift employees.
5. **Import and Clean review density**: Supervisors reviewing staged imports need to see per day `Late`, `Overtime`, and `Undertime` alongside each employee's `Total Present` and `Total Absent` directly in the **Import and Clean** table, while the `Sheet`, `#`, `Conflict`, and `Notes / Issue` columns consumed horizontal space needed for those payroll metrics.

Failing to resolve these gaps leaves Supervisors manually deleting other companies' rows on every biometric import, misreading empty generated Daily Attendance rows as saved data, and committing imports without seeing Late minutes or employee Present and Absent totals.

## Options considered

### Option 1: Targeted in place refinement of the Attendance service, staging DTOs, and WinForms grids with a minimal additive migration

Keep the existing Spec 0008 architecture (Supabase Storage retention, SHA256 duplicate checks, `attendance_imports` staging and post commit pruning, Summary Review unconfirmed checks, and `PayrollRunService.ReleaseAsync` guard), and apply targeted refinements: query Daily Attendance with `includeUnconfirmed: false`, filter extracted upload rows strictly by active company `employee_code` before Storage upload, add `attendance_files.skipped_row_count` and `attendance_imports.late_minutes`, compute live `TotalPresent` and `TotalAbsent` in `BuildDraftBatchDto`, and update the WinForms grids and modals.

**Pros**:
- Preserves all working Spec 0008 investments (Storage compression, Approved reopen cleanup, Projected reconciliation, Post Distribution Adjustments) with minimal blast radius.
- Keeps PostgreSQL `am_in`, `am_out`, `pm_in`, `pm_out` columns and the existing CSV template unchanged, avoiding breaking schema renames or broken templates.
- Persisting `skipped_row_count` and `late_minutes` ensures draft batches reload accurately across app restarts.

**Cons**:
- Repeating `Total Present` and `Total Absent` across daily rows adds two employee level summary columns to a daily table.
- Moving conflict and error text from dedicated columns into the `STATUS` pill, tooltip, and `StagedRowEditorModal` adds one extra hover or click to read long error messages.

### Option 2: Rebuild Import and Clean as a two level employee summary grid with a nested daily punches modal

Replace the daily staging table in **Import and Clean** with one summary row per employee showing `Late`, `Overtime`, `Undertime`, `Total Present`, `Total Absent`, and `Status`, moving all daily 1st Timezone, 2nd Timezone, and OT punch editing into a secondary popup grid per employee.

**Pros**:
- Eliminates repeated employee `Total Present` and `Total Absent` values on daily rows.
- Produces a shorter main grid when uploading large multi week workbooks.

**Cons**:
- Hides daily 1st Timezone, 2nd Timezone, and OT punches behind a modal click, slowing down quick visual verification of incomplete or late days.
- Requires building a new multi row nested editing modal instead of reusing the existing `StagedRowEditorModal` and row filter pills.

### Option 3: Zero migration in memory calculation and full PostgreSQL column rename to 1st and 2nd Timezone

Rename `am_in`, `am_out`, `pm_in`, `pm_out` to `first_tz_in`, `first_tz_out`, `second_tz_in`, `second_tz_out` in PostgreSQL, while keeping `skipped_row_count` and `late_minutes` purely in memory without adding columns.

**Pros**:
- Makes database column names match the WinForms UI labels literally.

**Cons**:
- Renaming live columns on `attendance` and `attendance_imports` creates a breaking database migration, breaks existing SQL scripts and queries, and risks errors across deployed clients.
- Computing `skipped_row_count` only in memory loses the skipped row notice as soon as a Supervisor resumes a saved `DRAFT` batch after restarting the app.

## Rationale

Option 1 directly resolves all five forces from Context while preserving the proven Spec 0008 pipeline. Turning off `includeUnconfirmed` only on **Daily Attendance** gives Supervisors a clean, strictly Supabase backed view of saved records while protecting payroll accuracy through **Summary Review** and the `ReleaseAsync` unconfirmed guard, and adding a **Record Attendance** toolbar button keeps manual single day entry one click away.

Filtering extracted rows by active company `employee_code` strictly before Supabase Storage upload solves multi company biometric exports at the boundary: other companies' rows never pollute `attendance_imports`, files containing zero active company employees fail fast without leaving orphaned Storage objects, and persisting `skipped_row_count` plus `late_minutes` keeps resumed draft batches transparent across restarts. Finally, relabeling `AM` and `PM` to `1st Timezone` and `2nd Timezone` in WinForms UI alone gives Morning and Night shift clarity with zero breaking database renames and zero disruption to existing CSV templates.
