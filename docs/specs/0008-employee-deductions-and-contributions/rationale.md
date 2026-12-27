# 0008. Rationale: employee deductions and contributions

Build spec: see [index.md](index.md).

## Context

The company already has dated rates for SSS, PhilHealth, and Pag-IBIG, a tax table, company deduction categories, and loans, all from [0005](../0005-company-payroll-configuration-and-runs/index.md). The employee form also has benefit fields, from [0006](../0006-employee-form-shifts-and-benefits/index.md) and [0007](../0007-multi-company-withholding-and-account-fields/index.md). The two were built separately and do not agree with each other.

Reading the code on 2026-12-27 showed four gaps:

| Gap | Cause | Effect |
|---|---|---|
| Company rates do not reach the employee share | The form saves `0.00`, and `PayrollCalculator.Contribution` treats any saved number as a custom amount | A ticked employee with `0.00` pays nothing, while the employer share is still counted |
| Cash Bond, Others, and the typed tax amount do nothing in payroll | `PayrollCalculator` never reads them | The form promises a deduction that never happens |
| A loan can be deducted twice | `employee_deductions` has no company, and the check for booked amounts skips the same cutoff | Two companies can each deduct a full installment |
| Tax has no schedule | `SaveContributionFrequencyAsync` accepts only the three contributions | FR-DED-012 and FR-CON-008 are not met |

These are pay records and government contributions, so a silent wrong amount is worse than a stopped payroll. Supervisors run payroll and are limited to their own companies. An employee can belong to several companies. Approved payrolls must never change.

## Options considered

### Option 1: Company rules in configuration, with settings per employee and company

Add one table that says, for each person, company, and contribution, whether to follow the company rule, use a custom amount, or skip it.

**Pros**:
- "Follow the company" and "zero" become different things, which removes the cause of the first gap.
- It fits the company limits already used for payroll, loans, and permissions.

**Cons**:
- It needs a data carry over and changes every path that edits company links.

### Option 2: Fix in place on `employee_benefits`

Keep the table and form, and treat a zero amount as "use the company rate".

**Pros**:
- It is the smallest change, with almost no new structure.

**Cons**:
- It has one row per person, so it cannot say which company deducts SSS.
- Zero keeps a hidden meaning, and Cash Bond still has no target or balance.

### Option 3: Everything in Payroll Configuration

Treat each contribution as a company category and pick the covered employees there.

**Pros**:
- There is one screen for all rules.

**Cons**:
- Supervisors would manage long lists of people inside a rules screen, and personal exceptions would be hard to see.

## Rationale

Option 1 matches how the work is done: a rate change is a company event, and an exception is about one person. An explicit choice in a dropdown also removes the hidden meaning of `0.00`, which is what caused the first gap. Option 2 is tempting because it is small, but it cannot answer which company deducts for a person in two companies, and that would force this migration later anyway.

**Smaller decisions**:
- **Cash bond reuses the loan tables.** A target collected over several payrolls behaves like a loan, including booking and release. The runner up was a separate bond table, which would copy that logic.
- **Bond returns are recorded outside payroll.** Payroll covers only active employees, and a bond is usually returned after someone leaves. The runner up was a payroll line, which needs a final pay feature first.
- **The form loses its benefit fields.** Two places to edit the same setting is how the current mismatch began. The runner up was to show the dropdowns in both places.
- **Second cutoff tax reuses the current table.** Doubling the tax on the average cutoff gives the monthly tax without a second table to maintain. The runner up was a separate monthly table.
- **The tax schedule stays configurable, with warnings.** Every payroll is the default and needs no guards. Second cutoff only is a choice the Supervisor confirms. The runner up was to postpone it until the accountant confirms the method.
- **One company per contribution is the working rule.** It avoids double deduction, and the accountant still needs to confirm it. The data model supports either answer.
