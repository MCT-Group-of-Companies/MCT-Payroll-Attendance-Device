# 0008. Rationale: Attendance and timekeeping import, cleaning, projected days, and adjustments

## Context

The MCT Payroll Attendance desktop application already has a basic attendance screen (`AttendanceTimekeepingControl`), a simple direct import service (`AttendanceImportService`), shift aware punch metrics (`PunchMetrics`), and a single day edit modal (`EditAttendanceModal`). However, comparing the current implementation against Section 2 of the Functional Requirements Specification (`FR-ATT-001` through `FR-ATT-019`) and the real biometric device Excel export reveals major gaps:

1. **Real biometric exports do not match a flat CSV table**: The actual workbook exported from the biometric timeclock contains 5 or more sheets (`Schedule Infor.`, `Att. Stat.`, `Att.log report`, `Exception Stat.`, and multi sheet Card Reports named `1.2`, `3.4.5`, and so on) with heavy merged cells, blank template rows, and optional `.xls` binary encoding. Loading the full workbook with ClosedXML fails on `.xls` files and wastes memory and storage on irrelevant device calculations.
2. **No staging or cleaning workflow**: Today, uploading a file writes valid rows straight to `attendance` and drops failed rows into an error list. Supervisors cannot inspect extracted rows, fix an unmatched employee ID, repair a missing punch, or resolve conflicts with existing records before committing.
3. **No space saving retention or duplicate protection**: `FR-ATT-018` requires retaining the original uploaded Excel file so Supervisors can retrieve it even after extracted entries are corrected, and `FR-ATT-019` requires detecting duplicate uploads. Storing uncompressed multi sheet Excel blobs in PostgreSQL would inflate database storage quickly, while skipping retention violates `FR-ATT-018`.
4. **Missing projected attendance, unconfirmed day tracking, and post distribution adjustments**: `FR-ATT-012` through `FR-ATT-017` require distinguishing projected estimates from actual punches, surfacing unconfirmed working days dynamically without classifying them as Present or Absent, reconciling projected rows when actual punches arrive, safely reopening `APPROVED` cutoffs when attendance changes, and handling `DISTRIBUTED` cutoff mistakes via next period adjustments rather than mutating locked records.

Without a clear design covering extraction, staging lifecycle, adaptive compression, Storage security, cutoff reopen cleanup, and adjustment reuse, implementation would risk bloating PostgreSQL, failing on live Supabase RLS, or breaking payroll locking invariants.

## Options considered

### Option 1: Fix in place (keep ClosedXML direct import, add an in memory preview modal and PostgreSQL `bytea` file storage)

Keep `AttendanceImportService` importing only `.xlsx` and `.csv` via ClosedXML, show an in memory preview modal before calling the existing insert loop, and store raw uploaded files in a `bytea` column on `attendance_files`.

**Pros**:
- No new NuGet packages (`ExcelDataReader`) and no Supabase Storage bucket or RLS setup.
- Fastest initial build for simple flat templates.

**Cons**:
- Fails on `.xls` binary files exported by many biometric devices, forcing Supervisors to manually convert files in Excel.
- Storing uncompressed Excel files in PostgreSQL `bytea` bloats the primary database and slows backups.
- In memory staging loses all cleaning progress if the Supervisor closes the app or switches companies mid review.

### Option 2: Strangler enhancement with lean Card Report staging, adaptive GZip Supabase Storage retention, and `payroll_adjustments` reuse (Chosen)

Add `ExcelDataReader` behind a pluggable `IAttendanceFileParser` to stream only Card Report sheets (plus flat CSV/Excel fallback), persist compact staging rows in `attendance_imports` while in `DRAFT` and delete them on commit or cancel, retain original files in a private Supabase Storage bucket (GZip compressed whenever smaller) behind a `SECURITY DEFINER` RLS helper and refreshable Supervisor JWT, compute `UNCONFIRMED` days dynamically from `employees.working_days`, reuse `PayrollRunService` reopen cleanup for `APPROVED` cutoffs, and store post distribution adjustments in the existing `payroll_adjustments` table plus a 1:1 `attendance_adjustment_details` companion table.

**Pros**:
- Reads both `.xls` and `.xlsx` biometric Card Report exports directly while skipping unused sheets, empty cards, empty days, and styling metadata.
- Keeps PostgreSQL lean by pruning `attendance_imports` upon commit or cancel and offloading original files to Supabase Storage (compressing `.xls` and `.csv` by 50 to 85 percent without bloating already compressed `.xlsx` files) while remaining 100 percent compliant with `FR-ATT-018`.
- Reuses existing `payroll_adjustments` (including its `ATTENDANCE` type, triggers, and `applied_payroll_id` tracking) instead of introducing a parallel adjustments table for Payroll Processing to merge later.
- Persistent `DRAFT` batches let Supervisors clean large imports across sessions without losing progress and commit atomically once every non excluded row is valid.
- Dynamic `UNCONFIRMED` computation using `employees.working_days` matches `PayrollCalculator.IsRestDay` and avoids inserting thousands of placeholder rows.

**Cons**:
- Requires creating the private `attendance-files` bucket and `SECURITY DEFINER` RLS helper in Supabase, plus adding `refresh_token` refresh to `SupabaseAuthClient`.
- Deleting `attendance_imports` rows after commit trades away post commit row level staging history in SQL (mitigated by structured commit `audit_logs` diffs and the immutable retained original file).
- Adds two small NuGet packages (`ExcelDataReader` and `System.Text.Encoding.CodePages`).

### Option 3: Edge Function file processing pipeline with stripped CSV archival

Upload raw Excel files to a Supabase Edge Function (Deno/TypeScript) that parses the workbook server side, discards the original Excel file to save maximum space, archives only a stripped CSV, and returns staging rows over HTTP.

**Pros**:
- Centralizes parsing logic on the server rather than inside the desktop app.
- Archiving only a stripped CSV minimizes object storage size.

**Cons**:
- Violates `FR-ATT-018`, which explicitly requires retaining and retrieving the original uploaded Excel file.
- Adds serverless cold start latency, Edge Function execution memory/time limits on large workbooks, and a second TypeScript parsing stack to maintain alongside the C# payroll engine.

## Rationale

Option 2 aligns with every constraint surfaced in Context, the existing codebase, and the engineer's decisions:

- **Card Report sheet streaming (`ExcelDataReader`)**: The engineer's real biometric workbook places every employee's categorized punches (`First time zone On-duty/Off-duty`, `Second time zone On-duty/Off-duty`, and `Overtime Check-In/Check-Out`) on Card Report sheets (`1.2`, `3.4.5`, and so on). Unlike `Exception Stat.` (which omits on time employees) and `Att. Stat.` (which only holds device totals), Card Report sheets include every employee and day in the exact slots Supervisors recognize. Streaming them with `ExcelDataReader` handles both `.xls` and `.xlsx` without loading styles or unused sheets, while `IAttendanceFileParser` keeps flat CSV and Excel templates working cleanly.
- **Space efficiency without sacrificing `FR-ATT-018` or RLS reliability**: Pruning `attendance_imports` on commit or cancel (while linking `attendance.attendance_file_id` directly to `attendance_files`) prevents unbounded staging growth in PostgreSQL. Using a UUID path uploaded before the DB transaction eliminates chicken and egg ID ordering, adaptive GZip compression avoids expanding already compressed `.xlsx` files while shrinking `.xls` and `.csv` by 50 to 85 percent, and a `SECURITY DEFINER` RLS helper avoids table grant failures on `public.employees` while blocking deletion of committed objects. Adding `refresh_token` refresh to `SupabaseAuthClient` keeps Storage calls working across 2 hour desktop sessions without ever shipping a `service_role` key.
- **Exact `employee_code` matching with safe fallback**: Matching sheet `ID` directly against active `role = 'EMPLOYEE'` `employees.employee_code` matches how the company maintains employee IDs, while surfacing unique exact name matches only as reviewable `WARNING_NAME_MATCH` suggestions prevents silent misattribution.
- **Reusing existing payroll mechanics**: Computing dynamic `UNCONFIRMED` days from `employees.working_days` matches `PayrollCalculator.IsRestDay`; reusing `PayrollRunService.ReopenAsync`'s cleanup on `APPROVED` cutoffs prevents stale `deduction_schedules` collisions (`23505`); and reusing `payroll_adjustments` (`adjustment_type = 'ATTENDANCE'`) with a 1:1 `attendance_adjustment_details` table plus `payroll_details.daily_rate` gives Payroll Processing one canonical adjustments pipeline while honoring `FR-PAY-019` and `FR-ATT-017`.

## Sample biometric workbook inventory (evidence)

Analyzed sample workbook (`5` sheets):
- `Schedule Infor.`: shift schedule grid (`ID`, `Name`, `Department`, day columns with shift codes `1`, `25-Ask for leave`, `26-Out`, `Null-Holiday`). Skipped by parser.
- `Att. Stat.`: device computed period summary totals (`Work hour`, `Late`, `Leave early`, `Overtime hour`, `Att. Days`, payment fields) with hyperlinks to `#1.2.A1`. Skipped by parser.
- `Att.log report`: single sheet raw concatenated timestamp log (`09:1909:5109:53`, `09:2009:2009:28`) per employee per day. Skipped by primary Card Report parser (kept documented as a future fallback option if another device omits Card Reports).
- `Exception Stat.`: tabular exception only report (`ID`, `Name`, `Department`, `Date`, `First time zone`, `Second time zone`, `Late`, `Leave early`, `Absence`). Skipped by parser because on time employees are omitted.
- `1.2` (Card Report sheet): `A1 = "Card Report"`, 3 side by side employee card blocks at 0 based column offsets `0` (`A..N`), `15` (`P..AC`), and `30` (`AE..AR`), separated by spacer columns `O` (`14`) and `AD` (`29`).
  - Header anchors per block offset `c`: Row 3 (`Dept.` at `c+1`, `Name` at `c+9`), Row 4 (`Date` range `YYYY-MM-DD ~ YYYY-MM-DD` at `c+1`, `ID` at `c+9`).
  - Daily punch anchors per block offset `c` across Rows 12 to 42: `WeekDate` (`c+0`), `First time zone On-duty` (`c+1` -> `am_in`), `First time zone Off-duty` (`c+3` -> `am_out`), `Second time zone On-duty` (`c+6` -> `pm_in`), `Second time zone Off-duty` (`c+8` -> `pm_out`), `Overtime Check-In` (`c+10` -> `ot_in`), `Overtime Check-Out` (`c+12` -> `ot_out`).
  - Empty 3rd card slot (`AE..AR` in a 2 employee export) and blank day rows (Rows 13 to 42) are skipped immediately during streaming extraction.
