# 0010. Payslip management

**Date**: 2026-12-28
**Status**: In Progress

## Summary

Payslips already exist in the app, so this improves them instead of starting over. A released payslip will never change again, even when the employee's record is edited later. Unreleased payslips are clearly marked DRAFT, PDFs no longer depend on a Windows printer, and Supervisors can search every past payslip in one place. For building, it means four new columns, two database rules, one payslip service, one shared page layout, and a History tab.

## Requirements

**User stories**:
- As a Supervisor, I want a released payslip to stay exactly as it was so that I can trust it months later.
- As a Supervisor, I want to download or print many payslips at once so that payday does not take hours.
- As a Supervisor, I want to search past payslips across employees so that I can answer a request quickly.

**Acceptance criteria**:
- **AC-1**: Approving a payroll creates one payslip for each employee in it. A payroll that is still open has no payslips.
- **AC-2**: Approval saves the employee code, employee name, company name, and shift with each payslip. Later edits to the employee or company do not change what the payslip shows, including its payslip ID.
- **AC-3**: Reopening a payroll and approving it again saves fresh details. After release they can never change. The database refuses an approval whose saved details are missing or do not match the current records.
- **AC-4**: The breakdown shows every earning, gross pay, every deduction, total deductions, and net pay from the saved payroll. The employer share is not shown on any payslip, on screen or in a file.
- **AC-5**: A payslip of an approved payroll shows a large DRAFT mark on every PDF and printed page, `DRAFT` as its status in the CSV, and does not say OFFICIAL. A payslip of a released payroll says OFFICIAL and has no DRAFT mark.
- **AC-6**: The company that paid the employee is the title at the top of the payslip, from the saved company name.
- **AC-7**: One payslip can be downloaded as PDF or CSV. Word and HTML are no longer offered. PDF works on a computer that has no printers installed.
- **AC-8**: The Supervisor can select several payslips in a cutoff and save them as one PDF, or print them in one job. Each employee starts on a new page.
- **AC-9**: A payslip with too many lines for one page continues on the next page, with the employee, period, and page number repeated. Page numbers restart for each employee (`Page 1 of 2`). Text is never smaller than 8 points on A4 or Letter paper, long labels wrap, and no line is lost.
- **AC-10**: The History tab lists every approved and released payslip of the active company, newest first, with no one year limit. It can be searched by employee name, employee code, or payslip ID, and filtered by year and status. It includes employees who are inactive or have left the company.
- **AC-11**: Each download and print is written to `audit_logs` before any file or print job starts. If that entry cannot be saved, nothing is produced. If the output then fails, a second entry records the failure. Cancelling the save or print window writes nothing.
- **AC-12**: State and amounts are read again from the database at the moment of download or print. If the payroll was reopened since the page loaded, even if it was approved again, nothing is produced and the Supervisor is asked to reload.
- **AC-13**: Only a Supervisor assigned to the company can list, view, download, or print its payslips. An Admin, or a Supervisor of another company, is refused.
- **AC-14**: The upgrade fills the four details for payrolls that are already approved or released, using the records as they are on upgrade day. It changes no amount and no payroll status.
- **AC-15**: A failed or interrupted save leaves no partial file and does not damage a file that was already there.
- **AC-16**: An employee, user account, or company with a released payroll cannot be permanently deleted. The message suggests deactivating instead. Records with no released payroll can still be deleted.

## Decision

**Chosen option**: Option 1: Improve the current payslips in place

Keep the saved payroll rows as the payslip record, save the printed details with them at approval, and send every download and print through one payslip service and one shared layout.

**Library**: `PDFsharp-GDI`, pinned to exactly `6.2.4` as `Version="[6.2.4]"`. This is the last version under the MIT license (free for commercial use). Versions 6.5.0 and later are AGPL and refuse to run without a license key, so do not upgrade without a new decision. No Agent Skill or MCP server is wanted for it (declined 2026-12-28).

**Implementation skills**: `mct-design-engineer` (local, `.agents/skills/mct-design-engineer/`) · `winforms-visual-qa` (local, `.agents/skills/winforms-visual-qa/`)

Payroll computation, approval, and release rules from [0005](../0005-company-payroll-configuration-and-runs/index.md) and [0008](../0008-employee-deductions-and-contributions/index.md) still stand. AC-16 replaces the permanent delete rules of [0003](../0003-role-based-authorization/index.md) (AC-5, AC-6, AC-7, AC-8) only where released pay exists.

## Rationale

Reasoning and options: see [rationale.md](rationale.md).

## Feature design

**Data model sketch**: four nullable columns on `payroll_details`. No new tables.

| Column | Type | Filled from, at approval |
|---|---|---|
| `employee_code_snapshot` | `text` null | `employees.employee_code` |
| `employee_name_snapshot` | `text` null | `employees.employee_name` |
| `company_name_snapshot` | `text` null | `companies.company_name` of the payroll's company |
| `shift_snapshot` | `text` null | The shift name shown for the employee (`EmployeeRecord.Shift`) |

`payroll_details` belongs to one `payrolls` row and one `employees` row, unique together (exists). `payroll_items` keeps each line's amount and label (exists).

**State transitions**: no new states.

| Payroll status | Payslip | Output |
|---|---|---|
| `DRAFT`, `FOR_REVIEW` | None | Not available |
| `APPROVED` | `DRAFT` | Allowed, with the DRAFT mark |
| `DISTRIBUTED` | `Released` | Allowed, marked OFFICIAL |

**Wording**:

| Place | Draft | Released |
|---|---|---|
| Subtitle under the company name, and CSV title line after the company name | `EMPLOYEE PAYSLIP` | `OFFICIAL EMPLOYEE PAYSLIP` |
| Status on screen and in the PDF | `Draft` | `Released` |
| Status in both CSV files | `DRAFT` | `Released` |

The old footer line is dropped. `Draft` replaces today's `Pending` label.

**Service surface** (`IPayslipService`, new, in `Services/Payroll/`):

| Method | Key inputs | Key outputs | Auth | Key errors |
|---|---|---|---|---|
| `SearchAsync` | session token, company ID, search text, year?, status?, page, page size | rows for the page, total count, years that have payslips | `ManagePayslips` in the company | Denied |
| `GetAsync` | session token, company ID, payroll detail ID | one `Payslip` | same | Denied, NotFound, Conflict (reopened) |
| `BeginOutputAsync` | session token, company ID, payroll detail IDs (1 or more), the `approved_at` the page loaded, kind (`DOWNLOAD`, `PRINT`), format (`PDF`, `CSV`, `SUMMARY_CSV`, `PRINTER`) | fresh `Payslip` list, audit entry ID | same | Denied, NotFound, Conflict, audit save failed |
| `RecordOutputFailedAsync` | session token, company ID, audit entry ID, short reason | done | same | Denied |

`BeginOutputAsync` is the only way to get a payslip for output. In one transaction it checks permission, loads the rows, refuses the whole batch if any row is missing, belongs to another company, or is no longer approved or released, or if `payrolls.approved_at` differs from the one the page loaded, then writes the audit entry. It replaces `RecordPayslipDownloadedAsync`.

**Rendering**:
- `PayslipLayout` turns a `Payslip` into pages and draws a page on an `XGraphics` (the PDFsharp drawing surface). PDF uses `XGraphics.FromPdfPage`. Printing uses `XGraphics.FromGraphics` inside `PrintDocument.PrintPage`. The layout exists once.
- PDF pages are A4. Printing scales the same page evenly to fit the printable area of the chosen paper, so Letter also works. That scaling can reach about 0.91, so the smallest font in the layout is 9 points.
- The font is Segoe UI. It is on every supported Windows PC and has the ₱ sign.
- PDFs are built off the UI thread, written to a temporary file in the target folder, then moved over the chosen name. The temporary file is deleted on failure.
- Print shows the Windows print dialog, then sends one job. Page range and selection are turned off in the dialog, and copies are honored. A cancel or any printer error raised by `Print()` (including `Win32Exception`) writes the failure entry. The old `PrintPreviewDialog` is removed, because its own print button would skip the audit entry. The page preview stays.

**Screens**:
- Payslips page, two tabs. **This Cutoff**: today's cards, search, table, preview, and `Release Payslips`, plus `Download Selected` and `Print Selected`. Both act on every ticked payslip, including those hidden by a search, and show the count, as in `Print Selected (12)`. Both are disabled when nothing is ticked. Ticks survive paging and searching, and clear when the cutoff or company changes. The select all box changes only the current search results.
- **History**: search box, year and status filters, a table (payslip ID, employee, pay period, payday, net pay, status) of 10 rows a page, and the same preview with Download and Print for one payslip.
- The employee profile Payslips tab stays and uses the same preview, download, and print code.
- Each list has loading, empty, no match, and error states. Buttons are disabled while an output is running.
- `Export Summary` (the CSV list of a cutoff) stays, with today's columns. It exports every ticked payslip, or all search results when nothing is ticked. It holds pay amounts, so it goes through `BeginOutputAsync` as `DOWNLOAD` with format `SUMMARY_CSV`, and takes names from the saved columns.

**Value sourcing**:

| Action | Value | Source |
|---|---|---|
| Any payslip | Employee code, name, company, shift | The four saved columns. If a column is null, the live record |
| Any payslip | Payslip ID | `PS-{period code}-{saved employee code}` (current format, now from the saved code) |
| Any payslip | Period, payday | `payroll_periods` row of the payroll |
| Any payslip | Lines and labels | `payroll_details.basic_salary` and `payroll_items` amount, remarks, and item category |
| Any payslip | Gross, deductions, net | Sum of the lines, as `PayrollResult` does today |
| Any payslip | DRAFT or OFFICIAL | `payrolls.status`, read inside `BeginOutputAsync` for output |
| History | Year filter choices | Distinct `payroll_periods.period_year` of the company's approved and released payrolls |
| History | Match on payslip ID | `PS-yyyy-MM`, then optional `A` or `B`, then optional `-` and the start of the saved employee code. The period part is read by fixed position into year, month, and cutoff, since codes may contain hyphens. An incomplete ID matches as far as it goes |
| History | Match on name or code | Contains the text, ignoring upper and lower case, in the saved columns (live record when null) |
| Page freshness | `approved_at` | `payrolls.approved_at`, carried on `Payslip`. Release does not change it |
| Single file name | `{payslip ID}` | Same as above |
| Batch file name | `Payslips_{company name}_{period code}`, with characters Windows forbids replaced, plus `_DRAFT` when unreleased | Saved company name, period, payroll status |
| Batch order | Employee name, then code | Saved columns |
| Audit entry | Module `PAYSLIP`; table `payrolls`; action `DOWNLOAD_PAYSLIP` or `PRINT_PAYSLIP`; record ID; payslip IDs, count, format, state | Request and loaded rows. Record ID is the payroll ID, since a batch covers one payroll |
| Failure entry | Action `DOWNLOAD_PAYSLIP_FAILED` or `PRINT_PAYSLIP_FAILED`; table `payrolls` and the same record ID; first entry ID; reason | `BeginOutputAsync` result and the error type, never the file path |

**Key invariants**:
- Payslip amounts are never computed again. They come only from saved payroll rows.
- The four columns are written only by approval and by the one upgrade fill.
- The existing database lock (`guard_payroll_children`) already blocks changes to rows of a released payroll, so the new columns are covered with no new trigger.
- A batch holds payslips of one payroll only.
- **Approval check** (database): when a payroll moves to `APPROVED`, a rule in `guard_payroll` compares the four columns of each row with the employee, company, and shift records, and raises an error if any is null or different. It only reads. Do not clear the columns on reopen: an update from inside that lock can collide with the row being edited.
- **Delete check** (database): `guard_payroll` and `guard_payroll_children` refuse to delete a `DISTRIBUTED` payroll or its rows, even when `app.allow_cascade_delete` is on. `EmployeeService`, `UserAccountService`, and `CompanyService` check first, so the user sees a clear message.

**Security model**: Supervisors of the company only, through `AuthorizationService` with `Permission.ManagePayslips`, checked on every call. Payslips hold personal and pay data covered by the Philippine Data Privacy Act (RA 10173), so audit entries are required. Entries hold IDs, never amounts or names.

**Critical test scenarios**:
- Approve, release, then change the employee's code, name, shift, and company name: the payslip and its ID stay the same, verifies **AC-2**, **AC-6**
- Reopen, edit the name, approve again: the payslip shows the new name, verifies **AC-3**
- Approved PDF has DRAFT on every page and released PDF has none, checked by reading the PDF text, verifies **AC-5**
- A payslip with 80 lines spans pages with every label present once, verifies **AC-9**
- Batch of 200: one PDF, each employee on a new page, in name order, verifies **AC-8**
- Audit save fails: no file and no print job. File write fails: failure entry exists, and the old file is unharmed, verifies **AC-11**, **AC-15**
- Payroll reopened, or reopened and approved again, after the page loaded: download is refused. Released after the page loaded: allowed, as OFFICIAL, verifies **AC-12**
- On PostgreSQL, approving with a null or outdated detail is refused, verifies **AC-3**
- Deleting an employee, user account, or company with released pay is refused, by the app and by direct SQL. One with only draft pay is deleted, verifies **AC-16**
- Admin and a Supervisor of another company are refused on all four methods, verifies **AC-13**
- History finds a payslip older than 24 cutoffs and one of an inactive employee, verifies **AC-10**
- Upgrade on a copy of the real database: totals and statuses are identical before and after, verifies **AC-14**

## Build plan

No build approach is on record, so this uses thin end to end slices (each step leaves a working app).

1. [ ] Add the four columns: entity, EF Core migration, `docs/migrations/v13_to_v14_payslip_snapshots.sql`, and `payroll_schema_v4.sql`, with the upgrade fill and the updated `guard_payroll` and `guard_payroll_children` rules, satisfies **AC-3**, **AC-14**, **AC-16**
2. [x] Write the columns in `PayrollRunService.WriteDetailsAsync`. Carry the payroll detail ID and saved details on `PayrollRow` apart from the live `EmployeeRecord`, and use them in `PayslipId` and `Payslip`, satisfies **AC-1**, **AC-2**, **AC-3**, **AC-6**
3. [x] Build `IPayslipService` with `GetAsync`, `BeginOutputAsync`, and `RecordOutputFailedAsync`, register it in `AppServices`, and remove `RecordPayslipDownloadedAsync`, satisfies **AC-11**, **AC-12**, **AC-13**
4. [x] Add the pinned `PDFsharp-GDI` package and build `PayslipLayout` with paging, letterhead, and DRAFT mark, satisfies **AC-4**, **AC-5**, **AC-6**, **AC-9**
5. [x] Move single download and print to the service and layout on both screens, and remove the Word, HTML, print preview, and Microsoft Print to PDF code, satisfies **AC-4**, **AC-5**, **AC-7**, **AC-11**, **AC-15**
6. [x] Add selection, `Download Selected`, and `Print Selected`, and send `Export Summary` through the service, satisfies **AC-8**, **AC-11**
7. [x] Add `SearchAsync` and the History tab, satisfies **AC-10**, **AC-13**
8. [x] Add the released pay check and message to permanent delete in `EmployeeService`, `UserAccountService`, and `CompanyService`, satisfies **AC-16**
9. [x] Add the new actions to the audit log filter in `SystemAdminControl`, and update `PayslipServiceTests` and screen tests, satisfies **AC-11**

## Migration plan

**Strategy**: one additive step, then the new app version.

**Phases**:
1. Back up the database and close the app on every computer. The approval check stops an old copy from approving payrolls, with a database error.
2. In one transaction: add the columns, pause the triggers on `payroll_details` (`DISABLE TRIGGER USER`), fill rows of `APPROVED` and `DISTRIBUTED` payrolls where the columns are null, turn the triggers on again, then compare totals and statuses with those read at the start and cancel everything if any differ. Last, replace the two guard functions.
3. Install the new version.

The pause matters for approved rows too. Without it, the lock would send each approved payroll back to `FOR_REVIEW`. The fill writes `Night` when `employees.shift` is `NIGHT` and `Morning` otherwise, matching `EmployeeDirectoryService.FormatShiftDisplay`. Both the EF Core migration and the SQL script must include the guard changes, applied only where those functions exist. Run either the EF Core migration or the SQL script, not both.

**Rollback**: before phase 3, the transaction undoes itself on any error. After it, put back the two old guard functions first, then reinstall the old version. The columns can stay. Before upgrading again, reopen and approve again any payroll the old version approved, and check released ones by hand.

**Risks**: `DISABLE TRIGGER` locks the table for a moment and needs the table owner role. Details edited before the upgrade cannot be recovered, so old payslips show the values of upgrade day.

## Consequences

**Positive**:
- Released payslips stay the same for good, as FR-PS-006 asks.
- PDF works the same on every PC, and a full cutoff is one file.
- No payslip leaves the app without an audit entry.
- Released pay can no longer be erased by deleting a person or company.

**Negative / tradeoffs**:
- PDFsharp stays at 6.2.4. Later fixes, including security fixes, will not arrive under the free license. The risk is small because the app only writes PDFs and never opens them.
- Word and HTML downloads, and the Windows print preview window, go away.
- Download and print need a working database connection.
- Test or mistaken companies with released pay can only be deactivated.
- The two database rules do not run in the SQLite tests, so they need a check on a real PostgreSQL copy.
- Saved PDFs are not encrypted. Whoever holds the file can read it.
- An audit entry shows that output was started. A paper jam after Windows accepts the job is not recorded.

**Neutral**:
- `Pending` becomes `Draft` on payslip screens.

## Follow-up

- [ ] An employee paid by two companies in the same cutoff gets the same payslip ID in both. The company name tells them apart. Decide later whether the ID should include a company code.
- [ ] `Permission.ManagePayroll` still guards `ListForEmployeeAsync`, which feeds the profile tab. Both permissions belong to Supervisors today, so nothing is exposed.
- [ ] Later ideas, not in this version: year to date totals, company address and logo, sending payslips by email.
