# 0009. Attendance page Supabase display and company scoped import refinements

**Date**: 2026-12-26
**Status**: In Progress

## Summary

Daily Attendance will display only attendance rows actually saved in Supabase PostgreSQL, removing synthetic unconfirmed rows from that tab while keeping missing day checks active in Summary Review and Release Payslips. When a Supervisor imports a biometric Card Report or CSV/Excel file, the importer will match strictly by employee code to Card Report ID, skip any employee who is not active in the selected company, and store the skipped count. Both Attendance tables and edit dialogs will relabel AM and PM punch columns to 1st Timezone and 2nd Timezone, and the Import and Clean tab will show Late, Overtime, Undertime, Total Present, and Total Absent while removing Sheet, #, Conflict, and Notes / Issue.

See [rationale.md](rationale.md) for context, options considered, and detailed reasoning.

## Requirements

**User stories**:
- As a Supervisor, I want the Daily Attendance tab to show only attendance records actually stored in Supabase so that empty working days do not clutter the daily view before data is imported or recorded.
- As a Supervisor, I want Excel and CSV imports to match employees strictly by employee code against the Card Report ID and automatically skip employees from other companies so that shared biometric exports import cleanly for my active company only.
- As a Supervisor, I want 1st Timezone and 2nd Timezone punch labels plus Late, Overtime, Undertime, Total Present, and Total Absent in Import and Clean so that I can verify both Morning and Night shift punches and employee totals before committing.

**Acceptance criteria**:
- **AC-1**: `AttendanceTimekeepingControl` loads Daily Attendance with `includeUnconfirmed: false` so the **Daily Attendance** grid shows strictly persisted rows from Supabase `attendance` for the active company and selected payroll cutoff, with zero virtual `Unconfirmed working day` rows. The top header status text displays strictly `Company: {name} · {count} row(s)` reflecting persisted Supabase rows only (moving the unconfirmed count solely to the **Summary Review (N!)** tab badge), the `Unconfirmed` status filter matches only persisted rows whose `attendance_status == 'UNCONFIRMED'`, and a clear empty state appears when Supabase has zero rows for the cutoff. **Summary Review** and `PayrollRunService.ReleaseAsync` keep their existing dynamic missing working day checks unchanged.
- **AC-2**: The **Daily Attendance** toolbar includes a **Record Attendance** button that opens `RecordAttendanceModal`, populating its employee dropdown from `EmployeeService.ListAsync` filtered to active `role = 'EMPLOYEE'` records assigned to the active `company_id` (showing a warning toast if zero active employees exist). The date picker clamps to `[period.Start, period.End]` (defaulting to today clamped inside the cutoff), prompts confirmation if a persisted row already exists for that employee and date, collects 1st Timezone, 2nd Timezone, and optional OT punches plus required remarks, and saves through `AdjustDailyAttendanceAsync` (enforcing `status == 'ACTIVE'` for new inserts, `APPROVED` cutoff reopen confirmation, and `DISTRIBUTED` cutoff lock).
- **AC-3**: During `UploadAndExtractAsync`, extracted rows from `.xls`, `.xlsx`, and `.csv` files match strictly by trimmed case insensitive `employees.employee_code` against the Card Report `ID` (or flat file `Employee Code`) among active `role = 'EMPLOYEE'` records assigned to the active `company_id` in `employee_companies`. The `employee_name` match fallback (`WARNING_NAME_MATCH`) is removed from upload, revalidation, the draft stats bar, and filter pills (retaining `AttendanceDraftBatchDto.WarningNameMatchCount = 0` and optional `UpdateStagedRowRequest.ConfirmNameMatch = false` as inert fields for test compatibility). Rows with blank IDs, unknown IDs, inactive or non employee records, or employees assigned only to other companies are skipped before staging and recorded in `attendance_files.skipped_row_count`, audited in `audit_logs`, surfaced in a skipped rows banner on **Import and Clean**, and exposed in Tab 4 Files history via `UploadedAttendanceFileDto.SkippedRowCount`.
- **AC-4**: If an uploaded file yields zero rows matching any active `role = 'EMPLOYEE'` assigned to the active company after company filtering, `UploadAndExtractAsync` returns `ServiceErrorCode.ValidationError` stating how many rows were skipped, and neither uploads to Supabase Storage nor inserts `attendance_files` or `attendance_imports` rows.
- **AC-5**: Across **Daily Attendance**, **Import and Clean**, `EditAttendanceModal`, `RecordAttendanceModal`, `StagedRowEditorModal`, and inline time validation/error messages, punch labels display as `1ST TIMEZONE` (`1st Timezone In` and `1st Timezone Out`) and `2ND TIMEZONE` (`2nd Timezone In` and `2nd Timezone Out`) alongside `OT IN / OUT`. PostgreSQL column names (`am_in`, `am_out`, `pm_in`, `pm_out`) and the downloaded CSV template header (`EmployeeCode,Name,Date,AmIn,AmOut,PmIn,PmOut,OtIn,OtOut,Remarks`) remain unchanged.
- **AC-6**: The **Import and Clean** grid keeps one row per employee per day with columns `EMPLOYEE`, `DATE`, `1ST TIMEZONE`, `2ND TIMEZONE`, `OT`, `LATE`, `OVERTIME`, `UNDERTIME`, `TOTAL PRESENT`, `TOTAL ABSENT`, `STATUS`, and `CLEAN`, removing the `SHEET`, `#`, `CONFLICT`, and `NOTES / ISSUE` columns. Per row raw `LateMinutes` (before grace period, matching Summary Review, persisted in `attendance_imports.late_minutes`), `OvertimeHours`, `UndertimeHours`, and `DaysWorked` are computed via `PunchMetrics.Compute` on upload, draft load, and every row edit (clearing stale preview metrics on invalid, incomplete, or excluded rows, and preserving flat CSV `LateMinutes` on upload and commit). Per employee `TotalPresent` sums `DaysWorked` across the effective post commit cutoff outcome (batch `VALID`, `OVERWRITE`, and `RECONCILE_PROJECTED` rows inside `[period.Start, period.End]` plus non conflicting already committed actual rows in `attendance`, and for `KEEP`, unresolved conflict, error, incomplete, or excluded dates using any existing persisted `attendance` row's `DaysWorked`), and `TotalAbsent` computes `max(0, scheduledWorkingDays - TotalPresent)` from `AttendanceUnconfirmedHelper.GetScheduledWorkingDays` (`working_days`, excluding company holidays and dates before `date_hired`), updating live after any edit or exclusion. Note that `TotalAbsent` in Import and Clean reflects missing scheduled days (`scheduled - present`), whereas Summary Review's `AbsentDays` counts explicit `ABSENT` rows only.
- **AC-7**: In **Import and Clean**, row issues and existing attendance conflicts are rendered using compact `STATUS` pill labels (`Valid`, `Incomplete`, `Error`, `Conflict`, `Overwrite`, `Keep`, `Reconcile`, `Excluded`) with explicit `AntdUI.TTypeMini` colors in `MctTableHelper.CreateStatusTag`. Hovering a cell wires `AntdUI.Table.CellHover` plus `AntdUI.Tooltip.open` (with `MouseLeave` dismissal and row deduplication) to display `ErrorMessage` (or `Remarks` on `Valid` rows), full editing and conflict selection remain inside `StagedRowEditorModal` (removing the name match checkbox), and the batch toolbar keeps `Overwrite All` and `Keep All`.
- **AC-8**: The **Daily Attendance** grid adds a `LATE` column (raw `AttendanceRecord.LateMinutes`) alongside `OT` and `UT` (`EMPLOYEE`, `DATE`, `1ST TIMEZONE`, `2ND TIMEZONE`, `OT IN / OUT`, `LATE`, `OT`, `UT`, `REMARKS`, `STATUS`, `ACTION`). Compact duration formatting applies consistently (`LATE` as `{m}m` or `-` when `0`; Import and Clean `OVERTIME` / `UNDERTIME` as `{h:0.##}h` or `-`; `TOTAL PRESENT` / `TOTAL ABSENT` as `{d:0.##}` or `-` when `MatchedEmployeeId == null`). An additive PostgreSQL migration (`v11_to_v12_attendance_import_metrics.sql` plus matching EF Core migration and `docs/payroll_schema_v4.sql` update) adds `attendance_files.skipped_row_count` (`int`, not null, default `0`, `CHECK (skipped_row_count >= 0)`) and `attendance_imports.late_minutes` (`int`, nullable, `CHECK (late_minutes IS NULL OR late_minutes >= 0)`). All operations remain strictly Supervisor only and scoped to the active company through `AuthorizationService`.

## Decision

**Chosen option**: Option 1: Targeted in place refinement of the Attendance service, staging DTOs, and WinForms grids with a minimal additive migration.

Extend the existing Spec 0008 Attendance pipeline incrementally: turn off virtual unconfirmed rows in Daily Attendance, filter extracted upload rows strictly by active company `employee_code` before Storage upload and staging, add `skipped_row_count` and `late_minutes` via an additive migration, compute live employee `TotalPresent` and `TotalAbsent` in `BuildDraftBatchDto`, and update the WinForms grids and modals to 1st Timezone and 2nd Timezone labels plus the streamlined Import and Clean columns.

**Implementation skills**: `mct-design-engineer` (`local`, `.agents/skills/mct-design-engineer/`) · `winforms-visual-qa` (`local`, `.agents/skills/winforms-visual-qa/`) · `supabase-postgres-best-practices` (`supabase/agent-skills`, `C:\Users\User\.gemini\config\plugins\supabase\skills\supabase-postgres-best-practices\`)

## Rationale

Reasoning, context, and options considered: see [rationale.md](rationale.md).

## Feature design

### Data model sketch

1. **`attendance_files`** (existing table, additive column)
   - PK: `attendance_file_id` (`bigint`)
   - FKs: `company_id` -> `companies.company_id` (N:1), `payroll_period_id` -> `payroll_periods.payroll_period_id` (N:1)
   - New column: `skipped_row_count` (`int`, not null, default `0`, `CHECK (skipped_row_count >= 0)`), recording how many extracted file rows were skipped because their ID did not match an active `EMPLOYEE` in `company_id`.
   - Semantics note: `extracted_row_count` records the count of active company rows actually staged into `attendance_imports`; `skipped_row_count` records rows filtered out before staging.

2. **`attendance_imports`** (existing table, additive column, pruned on commit or cancel)
   - PK: `import_id` (`bigint`)
   - FKs: `attendance_file_id` -> `attendance_files.attendance_file_id` (N:1, `ON DELETE CASCADE`), `matched_employee_id` -> `employees.employee_id` (N:1, `ON DELETE SET NULL`)
   - New column: `late_minutes` (`int`, nullable, `CHECK (late_minutes IS NULL OR late_minutes >= 0)`), persisted alongside `days_worked`, `overtime_hours`, and `undertime_hours`, and recomputed by `PunchMetrics.Compute` on upload, draft load, and row edits (reset to `null` on invalid, incomplete, or excluded rows, and `0` on blank punch `ABSENT` rows).
   - Unchanged columns: `am_in`, `am_out`, `pm_in`, `pm_out`, `ot_in`, `ot_out` keep their PostgreSQL names and map to `1st Timezone` (`am_in`, `am_out`), `2nd Timezone` (`pm_in`, `pm_out`), and `OT` (`ot_in`, `ot_out`) in WinForms UI.
   - Check constraint note: keep `WARNING_NAME_MATCH` allowed in the existing DB CHECK constraint for safe backward compatibility with any pre existing drafts, while service logic no longer emits `WARNING_NAME_MATCH`.

3. **`attendance`** (existing table, no schema change)
   - PK: `attendance_id` (`bigint`), unique index `ux_attendance_employee_company_date` on `(employee_id, company_id, attendance_date)`.
   - Daily Attendance queries strictly from this table (`includeUnconfirmed: false`).

4. **`employees` and `employee_companies`** (existing tables, read only here)
   - Active company lookup filters `employees.role = 'EMPLOYEE'`, `employees.status = 'ACTIVE'`, and `employee_companies.company_id = activeCompanyId`, keyed by trimmed lowercase `employees.employee_code`.

### State transitions

- **Upload and company filter pipeline**:
  - `Raw file` -> validate extension and size -> SHA256 duplicate check -> parse rows via `AttendanceFileParserDispatcher` -> filter rows against active company `employee_code` set -> if `0` matching rows remain, fail with `ValidationError` (no Storage upload, no DB write) -> upload to Supabase Storage -> insert `attendance_files` (`DRAFT`, with `skipped_row_count`) and matching `attendance_imports` rows -> validate and compute metrics (`DaysWorked`, `LateMinutes`, `OvertimeHours`, `UndertimeHours`).
- **Staged row statuses (`attendance_imports.status`)**:
  - `ERROR` (invalid date, outside cutoff, before `date_hired`, inside `DISTRIBUTED` cutoff, duplicate employee and date in same file, invalid punch order) -> `VALID` or `WARNING_CONFLICT` after edit, or `EXCLUDED`.
  - `WARNING_INCOMPLETE` (unpaired 1st Timezone, 2nd Timezone, or OT punch) -> `VALID` or `WARNING_CONFLICT` after edit, or `EXCLUDED`.
  - `WARNING_CONFLICT` (existing `attendance` row for employee and date) -> resolved via `OVERWRITE`, `KEEP`, or auto `RECONCILE_PROJECTED`, or `EXCLUDED`.
  - `WARNING_NAME_MATCH` is retired from active validation flow.

### Service and UI interface surface

No new service interfaces are needed; extend existing DTOs in `Services/Attendance/AttendanceModels.cs` and update `AttendanceImportService` and `AttendanceTimekeepingControl` + modals.

| Surface / DTO | Key changes | Auth | Key errors |
|---|---|---|---|
| `UploadAndExtractAsync` | Parse and filter extracted rows by active company trimmed case insensitive `employee_code` before Storage upload; count skipped rows in `attendance_files.skipped_row_count`; fail early if `0` matching rows remain; compute and persist `late_minutes` on staged rows; include `skipped_row_count` in `UPLOAD_DRAFT` audit payload. | Supervisor (`ManageAttendance`, active company) | `ValidationError` (0 active company matches, >10 MB, unsupported format), `DuplicateFileDetected`, `StorageUploadFailed`, `Forbidden` |
| `ListDraftBatchesAsync` / `GetDraftBatchAsync` / `UpdateStagedRowAsync` | Recompute `DaysWorked`, `LateMinutes`, `OvertimeHours`, `UndertimeHours` via `PunchMetrics.Compute`; compute per employee `TotalPresent` and `TotalAbsent` in `BuildDraftBatchDto`; reject assigning a `MatchedEmployeeId` outside active company `EMPLOYEE` list; never emit `WARNING_NAME_MATCH`. | Supervisor (`ManageAttendance`, active company) | `ValidationError`, `Conflict` (not `DRAFT`), `NotFound`, `Forbidden` |
| `ListDailyAttendanceAsync` | Keep `includeUnconfirmed` parameter (defaulting to `false` for UI calls from `AttendanceTimekeepingControl`) so Daily Attendance returns persisted Supabase `attendance` rows only; `GetAttendanceSummaryAsync` and `CountUnconfirmedAttendanceAsync` remain unchanged. | Supervisor (`ManageAttendance`, active company) | `Forbidden` |
| `StagedAttendanceRowDto` | Add `int? LateMinutes`, `decimal TotalPresent`, `decimal TotalAbsent` (retaining `SourceSheet`, `RowNumber`, `ConflictResolution`, and `ErrorMessage` in the DTO for `StagedRowEditorModal`, tooltips, and validation while hiding them from the main table). | Internal DTO | none |
| `AttendanceDraftBatchDto` / `UploadedAttendanceFileDto` | Add `int SkippedRowCount` (default `0`) to both DTOs; retain `WarningNameMatchCount` (always `0`) and optional `UpdateStagedRowRequest.ConfirmNameMatch = false` as inert fields for caller compatibility. | Internal DTO | none |
| `AdjustDailyAttendanceAsync` | Enforce `employee.Status == "ACTIVE"` when inserting a new attendance row for a date with no existing record (while still permitting edits to already recorded rows for inactive employees). | Supervisor (`ManageAttendance`, active company) | `ValidationError`, `ApprovedCutoffConfirmationRequired`, `DistributedCutoffLocked` |
| `AttendanceTimekeepingControl` (Daily Attendance tab) | Pass `includeUnconfirmed: false`; update columns to `EMPLOYEE`, `DATE`, `1ST TIMEZONE`, `2ND TIMEZONE`, `OT IN / OUT`, `LATE`, `OT`, `UT`, `REMARKS`, `STATUS`, `ACTION`; add **Record Attendance** toolbar button; update empty state copy; show strictly `Company: {name} · {count} row(s)` in top status text while `Summary Review (N!)` shows unconfirmed count. | Active Supervisor session | Standard `HandleAuthorizationFailure` handling |
| `AttendanceTimekeepingControl` (Import and Clean tab) | Update grid columns to `EMPLOYEE`, `DATE`, `1ST TIMEZONE`, `2ND TIMEZONE`, `OT`, `LATE`, `OVERTIME`, `UNDERTIME`, `TOTAL PRESENT`, `TOTAL ABSENT`, `STATUS`, `CLEAN`; remove `SHEET`, `#`, `CONFLICT`, `NOTES / ISSUE`; remove `Name Matches` from draft stats bar and filter; show skipped rows summary banner when `SkippedRowCount > 0`; map compact `STATUS` pills in `MctTableHelper.CreateStatusTag` and wire `Table.CellHover` + `AntdUI.Tooltip.open` (with `MouseLeave` dismissal); keep `Overwrite All`, `Keep All`, `Cancel Draft`, and `Commit to Attendance`. | Active Supervisor session | Standard `HandleAuthorizationFailure` handling |
| `EditAttendanceModal`, `RecordAttendanceModal`, `StagedRowEditorModal` | Relabel `AM In` / `AM Out` to `1st Timezone In` / `1st Timezone Out` and `PM In` / `PM Out` to `2nd Timezone In` / `2nd Timezone Out` (including validation messages); remove name match checkbox from `StagedRowEditorModal`; build `RecordAttendanceModal` sourcing active `EMPLOYEE` list from `EmployeeService.ListAsync`, clamping date to `[period.Start, period.End]` (defaulting to clamped today), and confirming overwrite if a persisted row already exists for that date. | Active Supervisor session | Inline field validation, `ApprovedCutoffConfirmationRequired`, `DistributedCutoffLocked` |

### Value sourcing

| Action | Value produced / displayed | Source |
|---|---|---|
| `UploadAndExtractAsync` | Active company employee match and `skipped_row_count` | Extracted `EmployeeCode` (Card Report Row 4 col `c+9` formatted cleanly via `CardReportExcelParser.FormatRawValue`, or flat file `Employee Code`) trimmed and lowercased, looked up in `employees` joined to `employee_companies` where `company_id == activeCompanyId`, `role == 'EMPLOYEE'`, and `status == 'ACTIVE'`. Every extracted row without a match increments `skipped_row_count` and is excluded from staging. |
| `UploadAndExtractAsync` / `ListDraftBatchesAsync` / `UpdateStagedRowAsync` / `CommitDraftBatchAsync` | Staged row `LateMinutes`, `OvertimeHours`, `UndertimeHours`, `DaysWorked` | Computed as raw metrics (before grace period, matching Summary Review) via `PunchMetrics.Compute(amIn, amOut, pmIn, pmOut, otIn, otOut, employeeShift, settingsForDate)` using `employees.shift_id` (falling back to company default shift) and `SettingHistory` effective on `attendance_date`. Blank punches set all four to `0` (preserving flat CSV `LateMinutes` when `DaysWorked` is supplied with blank punches, both on staging and commit). Invalid, incomplete, or excluded rows explicitly clear all four to `null` (displayed as `-`). Persisted on `attendance_imports` (`late_minutes`, `overtime_hours`, `undertime_hours`, `days_worked`). |
| `BuildDraftBatchDto` | Per employee `TotalPresent` | Effective cutoff total (`decimal`) for each `MatchedEmployeeId` across `[period.Start, period.End]`: starts from non conflicting already committed actual rows in `attendance` (`!is_projected`), applies staged batch `DaysWorked` for non excluded `VALID`, `OVERWRITE`, and `RECONCILE_PROJECTED` rows, and preserves any existing `attendance` row's `DaysWorked` on dates where the staged row is `KEEP`, unresolved `WARNING_CONFLICT`, `ERROR`, `WARNING_INCOMPLETE`, or `EXCLUDED`. Displays `-` if `MatchedEmployeeId == null`. |
| `BuildDraftBatchDto` | Per employee `TotalAbsent` | `Math.Max(0m, scheduledWorkingDays - TotalPresent)`, where `scheduledWorkingDays` is the count returned by `AttendanceUnconfirmedHelper.GetScheduledWorkingDays(period.Start, period.End, employee.WorkingDays, employee.DateHired, companyHolidays)` for the batch's `PayrollPeriod` (loading `holidays` for `company_id` in `[period.Start, period.End]` inside `LoadValidationContextAsync`). Displays `-` if `MatchedEmployeeId == null`. Note: reflects missing scheduled days (`scheduled - present`), distinct from Summary Review's explicit `ABSENT` row count. |
| `ListDailyAttendanceAsync` (Daily Attendance tab) | Daily grid rows and `LATE` column | Queried strictly from Supabase `attendance` rows (`includeUnconfirmed: false`) for `(company_id, period.Start..period.End)`. `1ST TIMEZONE` formats `AmIn / AmOut`, `2ND TIMEZONE` formats `PmIn / PmOut`, `OT IN / OUT` formats `OtIn / OtOut`, and `LATE` formats raw `AttendanceRecord.LateMinutes` (`{m}m` or `-` when `0`). |
| `RecordAttendanceModal` -> `AdjustDailyAttendanceAsync` | Employee list, date, punches, remarks | Employee dropdown populated from `EmployeeService.ListAsync` filtered to active `role = 'EMPLOYEE'` records assigned to active `company_id`; date picker clamped to `[period.Start, period.End]` defaulting to today clamped inside the range; checks current persisted rows to confirm before overwriting an existing date; saved through `AdjustDailyAttendanceAsync` with required remarks. |
| **Import and Clean** `STATUS` pill and tooltip | Row issue or conflict summary | Compact pill labels mapped in `MctTableHelper.CreateStatusTag`: `Valid` (`Success`), `Incomplete` (`Warn`), `Error` (`Error`), `Conflict` (`Warn`), `Overwrite` (`Info`), `Keep` (`Default`), `Reconcile` (`Primary`), `Excluded` (`Default`). Wired via `AntdUI.Table.CellHover` + `AntdUI.Tooltip.open` (with `MouseLeave` dismissal and row deduplication) showing `ErrorMessage` on flagged rows or `Remarks` on `Valid` rows. |

### Key invariants

- **Strict Supabase truth on Daily Attendance**: Daily Attendance never fabricates in memory rows; every row displayed in the Daily Attendance grid has a real `AttendanceId` in Supabase `attendance`.
- **Zero cross company leakage on import**: No row belonging to another company or to an unknown or inactive ID ever enters `attendance_imports` during `UploadAndExtractAsync`.
- **No orphaned Storage objects on empty company match**: Company filtering runs before `SupabaseStorageClient.UploadAdaptiveAsync`, so uploading another company's file creates zero Storage objects and zero `attendance_files` rows.
- **Exact code matching only**: Matching uses trimmed case insensitive `employees.employee_code` exclusively; employee name matching is never applied automatically or as a warning suggestion.
- **Backward compatible storage and CSV template**: `am_in`, `am_out`, `pm_in`, `pm_out` database column names and the downloaded CSV template headers stay unchanged so existing queries, migrations, and Supervisor CSV templates continue working.
- **Live metric consistency**: Editing or excluding any staged row immediately recomputes that row's `LateMinutes`, `OvertimeHours`, `UndertimeHours`, `DaysWorked`, and that employee's `TotalPresent` and `TotalAbsent` in the returned `AttendanceDraftBatchDto`.

### Security model

- Every service method continues enforcing `IAuthorizationService.AuthorizeAsync(sessionToken, Permission.ManageAttendance, targetCompanyId: companyId)` with live PostgreSQL verification.
- Active company filtering on import enforces `employees.role = 'EMPLOYEE' AND employees.status = 'ACTIVE'` joined with `employee_companies.company_id = companyId`, preventing Supervisors from staging or inspecting attendance for employees in companies they are not actively viewing.
- Multi company employees (assigned to both Company A and Company B in `employee_companies`) are imported strictly into the active `company_id` without touching or conflicting with the other company's `attendance` rows (keyed by `(employee_id, company_id, attendance_date)`).
- `UPLOAD_DRAFT` audit entries record both `extracted_row_count` (staged for active company) and `skipped_row_count` (filtered out).

### Critical test scenarios

- **Supabase only Daily Attendance and Summary Review separation**: With an active employee and zero rows in `attendance`, verify `ListDailyAttendanceAsync(..., includeUnconfirmed: false)` returns `0` rows while `GetAttendanceSummaryAsync` and `CountUnconfirmedAttendanceAsync` still report the employee's missing working days, verifies **AC-1**.
- **Manual Record Attendance flow**: Call `AdjustDailyAttendanceAsync` for a date with no existing row in `attendance` (simulating the Daily Attendance Record Attendance modal); verify upsert succeeds, respects `APPROVED` reopen confirmation and `DISTRIBUTED` lock, and displays on Daily Attendance with `LateMinutes`, verifies **AC-2**, **AC-8**.
- **Strict Employee Code matching and company skip**: Upload a Card Report containing employees from Company A (matching `employee_code`), Company B (other company), an inactive employee, an Admin/Supervisor, and an unmatched ID whose name happens to match a Company A employee; verify only active Company A `EMPLOYEE` rows matching `employee_code` are staged, `SkippedRowCount` equals the exact count of skipped rows, and zero `WARNING_NAME_MATCH` rows are created, verifies **AC-3**.
- **Zero matching company employees rejected before Storage**: Upload a workbook where all rows belong to Company B while active company is Company A; verify `ValidationError` is returned with the skipped count, `ISupabaseStorageClient.UploadAdaptiveAsync` is never called, and no `attendance_files` row is inserted, verifies **AC-4**.
- **Live staged metrics, `TotalPresent`, and `TotalAbsent`**: Upload punches with lateness, overtime, undertime, half day, and an incomplete pair; verify `attendance_imports.late_minutes`, `OvertimeHours`, `UndertimeHours`, `TotalPresent`, and `TotalAbsent` (`max(0, scheduledWorkingDays - TotalPresent)`, excluding holidays and pre hire dates); edit the incomplete row to valid punches and exclude another row, verifying `TotalPresent` and `TotalAbsent` recalculate accurately, verifies **AC-6**, **AC-8**.
- **Conflict status and UI label alignment**: Verify staged conflicts expose `WARNING_CONFLICT` with `ConflictResolution` (`OVERWRITE`, `KEEP`, `RECONCILE_PROJECTED`), `KEEP` preserves the existing row's `DaysWorked` in `TotalPresent`, bulk `ApplyBatchConflictResolutionAsync` still works, CSV template keeps `EmployeeCode,Name,Date,AmIn,AmOut,PmIn,PmOut,OtIn,OtOut,Remarks`, `UploadedAttendanceFileDto.SkippedRowCount` is populated, and WinForms column headers / modals render `1ST TIMEZONE` and `2ND TIMEZONE` with compact `STATUS` pills and hover tooltips, verifies **AC-5**, **AC-6**, **AC-7**, **AC-8**.

## Build plan

*Build approach note: root `AGENTS.md` has not yet recorded a build approach, so this plan follows **Tracer Bullet** (thin end to end vertical slices from database and services through WinForms UI).*

1. **Additive schema migration and entity alignment**: Add `v11_to_v12_attendance_import_metrics.sql` (including `CHECK (skipped_row_count >= 0)` and `CHECK (late_minutes IS NULL OR late_minutes >= 0)`), matching EF Core migration (`AddAttendanceImportMetricsAndSkippedCount`), `docs/payroll_schema_v4.sql` sync, `AttendanceFileEntity.SkippedRowCount`, and `AttendanceImportEntity.LateMinutes`, satisfies **AC-3**, **AC-6**, **AC-8**.
2. **Service company filtering, strict ID matching, and live staged totals**: Update `AttendanceModels.cs` (`StagedAttendanceRowDto`, `AttendanceDraftBatchDto`, `UploadedAttendanceFileDto`) and `AttendanceImportService` (`UploadAndExtractAsync`, `LoadValidationContextAsync`, `ValidateStagedRows`, `BuildDraftBatchDto`, `CommitDraftBatchCoreAsync`, `AdjustDailyAttendanceCoreAsync`) to filter rows by active company `employee_code` before Storage upload, reject zero match files early, remove `WARNING_NAME_MATCH`, persist `skipped_row_count` and `late_minutes`, clear stale preview metrics on invalid/incomplete/excluded rows, carry flat CSV `LateMinutes` through commit, enforce `status == 'ACTIVE'` on new manual inserts, and compute live effective cutoff `TotalPresent` and `TotalAbsent` (combining batch rows with non conflicting persisted actual rows and respecting `KEEP`), satisfies **AC-2**, **AC-3**, **AC-4**, **AC-6**, **AC-8**.
3. **Daily Attendance Supabase only view, `LATE` column, 1st and 2nd Timezone labels, and `RecordAttendanceModal`**: Update `AttendanceTimekeepingControl` Daily Attendance tab to call `ListDailyAttendanceAsync(..., includeUnconfirmed: false)`, show strictly `Company: {name} · {count} row(s)` in the top header, rename punch headers to `1ST TIMEZONE` and `2ND TIMEZONE`, add the `LATE` column (`{m}m` or `-`) and clean empty state, update `EditAttendanceModal` labels and validation messages, and add the **Record Attendance** toolbar button with `RecordAttendanceModal` (sourcing active employees via `EmployeeService.ListAsync`, clamping dates to `[period.Start, period.End]`, and confirming overwrites), satisfies **AC-1**, **AC-2**, **AC-5**, **AC-8**.
4. **Import and Clean column overhaul, Files skipped count, compact `STATUS` pills, and hover tooltips**: Update `AttendanceTimekeepingControl` Import and Clean tab to the 12 column layout (`EMPLOYEE`, `DATE`, `1ST TIMEZONE`, `2ND TIMEZONE`, `OT`, `LATE`, `OVERTIME`, `UNDERTIME`, `TOTAL PRESENT`, `TOTAL ABSENT`, `STATUS`, `CLEAN`), remove `SHEET`, `#`, `CONFLICT`, `NOTES / ISSUE`, and `Name Matches` stats/filter, add the skipped rows banner and Files history skipped count display, map compact `STATUS` pills in `MctTableHelper.CreateStatusTag`, wire `Table.CellHover` + `AntdUI.Tooltip.open` (with `MouseLeave` cleanup), and update `StagedRowEditorModal` labels to `1st Timezone` / `2nd Timezone` while removing the name match checkbox and keeping `TabularAttendanceFileParser.GenerateSampleCsvTemplate()` unchanged, satisfies **AC-3**, **AC-5**, **AC-6**, **AC-7**.
5. **Automated unit tests**: Add and update xUnit + SQLite in memory tests covering `includeUnconfirmed: false` vs Summary Review, strict `employee_code` company filtering, zero match early rejection (no Storage call), `skipped_row_count` (draft + Files history) and `late_minutes` persistence, stale metric clearing and flat CSV `LateMinutes` commit, live `TotalPresent` and `TotalAbsent` recalculation on edit/exclude/partial upload/`KEEP`, manual record upsert + active employee guard, and unchanged CSV template headers, satisfies **AC-1**, **AC-2**, **AC-3**, **AC-4**, **AC-5**, **AC-6**, **AC-7**, **AC-8**.

## Migration plan

**Strategy**: Additive backward compatible migration (single deployment, zero downtime)

**Phases**:
1. Run `v11_to_v12_attendance_import_metrics.sql` (or apply the EF Core migration) on Supabase PostgreSQL: adds `skipped_row_count integer NOT NULL DEFAULT 0` on `attendance_files` and `late_minutes integer NULL` on `attendance_imports`, and updates `docs/payroll_schema_v4.sql`.
2. Deploy the updated desktop binary. Existing `attendance` rows and pre existing `DRAFT` batches load cleanly (`skipped_row_count = 0`, `late_minutes` recomputed on draft load).

**Rollback**:
- Application rollback: revert to the previous desktop binary; both added columns are safe defaults or nullable and ignored by older builds.
- Database rollback: drop `attendance_files.skipped_row_count` and `attendance_imports.late_minutes`.

**Risks**:
- Supervisors accustomed to clicking `Record` on virtual unconfirmed rows in Daily Attendance will now use the **Record Attendance** toolbar button or **Import Excel / CSV**; clear empty state text guides them directly.
- Strict `employee_code` matching means any employee whose biometric device Card Report `ID` does not match `employees.employee_code` will be skipped on upload until their Employee Code is aligned in Employee Management (supported via Spec 0007 editable Employee Code).

## Consequences

**Positive**:
- Daily Attendance reflects exact Supabase database truth with zero confusing synthetic empty rows.
- Shared biometric Card Report files containing multiple companies import cleanly into each company without manual row deletion or error noise.
- `1st Timezone` and `2nd Timezone` labels fit both Morning and Night shift employees naturally without breaking PostgreSQL columns or existing CSV templates.
- Supervisors see Late, Overtime, Undertime, Total Present, and Total Absent directly inside Import and Clean before committing to Supabase.

**Negative / tradeoffs**:
- Removing `Notes / Issue` and `Conflict` columns from the Import and Clean table requires hovering a row's status pill or opening the Clean modal to read the full error text (mitigated by clear status pill labels, hover tooltips, and keeping the top `Overwrite All` / `Keep All` bulk buttons).
- Repeating `Total Present` and `Total Absent` on each daily row of an employee uses two extra columns in the daily grid (mitigated by removing four older columns `Sheet`, `#`, `Conflict`, and `Notes / Issue`, yielding a cleaner net layout).
- Strict `employee_code` matching removes automatic name match suggestions, so mismatched biometric IDs are skipped rather than prompted for confirmation (mitigated by displaying the exact skipped row count banner right after upload).

**Neutral**:
- Legacy `IAttendanceImportService.ImportAsync` (used only by older direct import unit tests) retains its existing contract so unrelated regression tests remain green.
- Existing `attendance_imports` CHECK constraint continues allowing `WARNING_NAME_MATCH` so no destructive constraint rewrite is needed while the service stops producing that status.

## Follow-up

- [ ] `supabase-postgres-best-practices` conventions are installed globally via the Supabase plugin but not yet listed in root `AGENTS.md`; add a pointer in root `AGENTS.md` so future PostgreSQL migrations load it automatically.
- [ ] Run `/check verify` against a real multi company biometric Card Report `.xls` or `.xlsx` export to confirm 1st Timezone and 2nd Timezone alignment, skipped row counts, and live Total Present / Total Absent updates on the rendered WinForms screen.
