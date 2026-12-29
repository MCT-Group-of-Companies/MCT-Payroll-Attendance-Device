# 0010. Rationale: payslip management

Build spec: see [index.md](index.md).

## Context

The requirements (FR-PS-001 to FR-PS-006) ask for payslips from approved or distributed payrolls, with a breakdown, download, print, history, and protection from change after distribution. Most of this was built with payroll runs in [0005](../0005-company-payroll-configuration-and-runs/index.md).

Reading the code on 2026-12-28 showed these gaps:

| Gap | Cause | Effect |
|---|---|---|
| Released payslips can change | `PayrollRunService.ToSheet` takes name, code, company, and shift from the live employee | Editing an employee changes old payslips, even their IDs. This breaks FR-PS-006 |
| Unreleased payslips look final | `DrawPayslipDocument` always prints OFFICIAL | A payslip handed out early may not match the final one |
| PDF depends on the PC | `ExportPayslipPdf` prints to `Microsoft Print to PDF` | Fails where that printer is missing |
| Audit gaps | The download entry is written before the save, with no failure entry. Printing has none | The log can claim a download that failed, and misses all printing |
| Lines can run off the page | Row height stops shrinking at 16 units and there is no second page | A long payslip can lose its last lines |
| Deleting erases payslips | Permanent delete turns on `app.allow_cascade_delete`, which the lock lets through | Deleting an employee or company removes its released payslips |
| History is hard to reach | The picker stops at 24 cutoffs, and full history is only in each profile | No search across employees, and people who left are hard to find |

Pay amounts are already saved and locked by database triggers. That part is sound and must not be disturbed. Payslips hold personal data covered by the Philippine Data Privacy Act (RA 10173).

## Options considered

### Option 1: Improve the current payslips in place

Add the missing details to the saved payroll row, and rebuild only output and history.

**Pros**:
- The existing lock covers the new columns with no new rules.
- Small upgrade, and the amounts stay untouched.

**Cons**:
- Exact page appearance is not kept. A later layout change also changes how old payslips look, though not their contents.
- The upgrade must pause the lock once.

### Option 2: Store the finished PDF at release

Create each PDF at release and keep it in Supabase Storage.

**Pros**:
- An exact copy, down to the page design.

**Cons**:
- Release would depend on many uploads, with partial failures to handle.
- More private files to protect, and drafts still need live drawing.

### Option 3: A separate payslips table

One row per payslip with its own number and details.

**Pros**:
- Clean separation, and room for things like sent or received dates.

**Cons**:
- One more table to lock and keep in step through approve, reopen, and approve again, for a strict one to one link.

## Rationale

The real defect is four values read from the wrong place. Option 1 fixes that where the lock already works, so FR-PS-006 is met without new rules. Option 2 solves a stricter need (identical pages) that nobody asked for, and puts network uploads inside the step that releases pay. Option 3 has no field today that needs its own table. It can be added later without losing anything.

The audit entry comes first because output cannot be taken back. An entry for a print that then failed is easy to explain. A payslip that left with no entry is not.

The approval check lives in the database because a forgotten PC with the old app could otherwise approve wrong details, and release would lock them in. Blocking permanent delete goes against part of [0003](../0003-role-based-authorization/index.md). It was changed on purpose, since history that a delete can erase is not history.

### PDF library

A test on 2026-12-28 used one drawing routine for a PDF and for a Windows graphics surface. With `PDFsharp-GDI` 6.2.4 both looked the same, including the ₱ sign, ñ, and a see through DRAFT mark, and a 200 page file saved without trouble. It was not tested on a physical printer.

| Choice | License | Verdict |
|---|---|---|
| PDFsharp 6.2.4 | MIT, published 2026-01-06, no vulnerabilities listed on NuGet | Chosen, pinned |
| PDFsharp 6.5.0 and later | AGPL (requires sharing your source code when you distribute the app, unless you buy a license) | Rejected. 6.5.1 also stopped with a license error in the test |
| QuestPDF | Free only below a company revenue limit | Runner up. Easier paging, but needs a license check, and has no direct route to a Windows print job |
| Microsoft Print to PDF | Part of Windows | Rejected. This is the current cause of failures |
