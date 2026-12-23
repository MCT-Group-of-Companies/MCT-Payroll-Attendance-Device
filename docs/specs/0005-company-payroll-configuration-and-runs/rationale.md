# 0005. Rationale: Company payroll configuration and payroll runs

This spec was written after the code was built. The product choices below were made by the project owner. The technical reasoning is taken from the code and the build work.

## Context

MCT runs payroll for several companies in one desktop app. Companies differ in pay schedule, allowances, deductions, and how they treat late time and overtime. A category or rate entered for one company must not show up in another.

Payroll rules also change over time. Government tables are updated, and companies revise their own rules. Pay that was already given must still show the rules used at that time, or payslips and records stop matching.

Before this work, much of the payroll data lived in local files on one computer, and screens worked out pay separately. That could not be shared, audited, or trusted to give the same number twice. [Spec 0003](../0003-role-based-authorization/index.md) had also deferred saving payrolls to PostgreSQL.

Decisions from the owner that shaped the design:
- The fingerprint device only exports a file, so there is no live connection to it.
- Settings are per company, and a new category is visible only in the company that made it.
- The Supervisor handles everything, including government rates. The Admin has no part in it.
- A changed SSS (or other) rate applies only to that company.
- Leave is left out, and holiday work pays normal pay by default for now.

## Options considered

### Option 1: Company settings, with one shared set of government rates

Settings and categories belong to a company, but SSS, PhilHealth, Pag-IBIG, and tax are one table for everyone. This was the first version built (v7).

**Pros**:
- A government change is entered once.
- Companies cannot drift onto different legal rates.

**Cons**:
- A Supervisor of one company would change pay in every company.
- It needs someone above the Supervisors to own the rates, and the owner did not want that.

### Option 2: Dated rules per company, live pay until approval, then a saved copy

Every rule, including government rates, can belong to a company and has a start date. Shared starting rates are used until a company saves its own. Open payrolls are computed live. Approval saves every pay line.

**Pros**:
- One company can never affect another.
- Approved pay stays the same whatever changes later.
- Attendance fixes show at once while a cutoff is open.

**Cons**:
- Each company must keep its own government rates up to date once it has saved them.
- More tables and date rules to understand and test.

No other options were recorded at the time.

## Rationale

The owner's rule that a rate change applies only to that company ruled out Option 1. Option 2 keeps its main benefit through the shared starting rates: a new company can run payroll at once without typing any tables.

Start dates solve the change over time problem without copying whole rule sets. Using the rules on the first day of a cutoff means a cutoff is never split between two sets of rules. Schedule and contribution frequency changes wait for the 1st of a month because a change between two cutoffs could skip a day or deduct a contribution twice.

Pay is saved only at approval. Before that, attendance is still being corrected, so a saved number would go stale. After that, the number is a record of what was paid and must not move, so the lines and labels are copied instead of recomputed. Loan balances wait for release because an approved payroll can still be reopened.

A single calculator with no database access keeps the pay rules easy to test, and it is why every screen agrees. The app checks company ownership first and gives clear messages. The database triggers are the second line, so a mistake in the app still cannot mix two companies.
