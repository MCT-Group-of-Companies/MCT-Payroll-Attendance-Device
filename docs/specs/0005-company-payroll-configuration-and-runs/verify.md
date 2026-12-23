# Verify: company payroll configuration and payroll runs · spec 0005 · updated 2026-12-23
_Steps derived from spec 0005 acceptance criteria. `/check verify` runs these; `/test` locks the durable ones._

Run the manual steps only after the v9 update is on the database you are using. Use a test company, not real payroll.

## UI / manual
- [ ] Sign in as an Admin -> `Payroll Configuration` is not in the sidebar -> AC-1
- [ ] As a Supervisor with companies A and B, add a deduction in A, then switch to B -> it is not listed in B and does not appear in B's payroll -> AC-2
- [ ] Change the SSS table in A from the 1st of this month, then open B's Contributions tab -> B still shows its old table -> AC-3
- [ ] Try to save a setting that starts before the current cutoff -> refused with the earliest date allowed -> AC-4
- [ ] Import a real file from the fingerprint device -> times, late, and overtime match the device report; bad rows show a reason -> AC-7
- [ ] Leave one day with a missing clock out and press approve -> refused, naming the employee and date; fix the day and approve again -> AC-7, AC-9
- [ ] Add a holiday that someone worked -> pay does not change; set the regular holiday rate to 2 for this cutoff -> holiday pay appears -> AC-6
- [ ] Edit an employee's bonus, close the page, and open it again -> the bonus is still there; clear it -> the computed pay returns -> AC-12
- [ ] Approve a payroll, then change an employee's salary -> the approved pay stays the same -> AC-8
- [ ] Try to correct attendance and to add a holiday inside that approved cutoff -> both refused -> AC-10
- [ ] Add a loan, approve, reopen, approve again, then release -> the balance goes down once, on release -> AC-11
- [ ] After release -> there is no way to reopen or edit, and the payslip matches the payroll page -> AC-8
- [ ] Open 13th month -> the amount equals total basic earned ÷ 12, and the number of cutoffs covered is shown -> AC-13
- [ ] Open the History tab, and `System Admin` Audit Logs as an Admin -> the changes above are listed with the person and time -> AC-14
- [ ] Look through the Supervisor screens -> there is no leave option -> AC-15

## Commands
- [x] All tests in `tests/MCT.PayrollAttendance.Tests` (run in four groups, from a separate build folder because the app was open) -> 99 of 99 passed on 2026-12-23 -> AC-1 to AC-14
- [x] `PayrollRunTests` and `PayrollConfigurationTests` on a temporary PostgreSQL 18 with schema v4 plus the v7, v8, and v9 scripts -> all passed but one. `DeletingCompany_RemovesItsConfigurationOnly` expects 6 built in item types, and the scripts add 20. The test number is wrong for that setup, not the app -> AC-1 to AC-5, AC-8 to AC-13
- [x] `v8_to_v9_payroll_runs.sql` run twice on that temporary database -> no errors -> AC-8
- [x] Back up the live database, run `v8_to_v9_payroll_runs.sql` on it, then check that `holidays`, `employees.rest_days`, `attendance.night_minutes`, and `payroll_details.basic_earned` exist -> AC-6, AC-7, AC-8, AC-13
- [x] After merging `origin/dev`, build and run all tests again -> 116 of 116 passed on 2026-12-23 -> AC-1 to AC-14

## Acceptance criteria coverage
| Criteria | Automated tests |
|---|---|
| AC-1 | `AdminAndOtherCompaniesSupervisor_CannotUsePayrollLoansOrHolidays`, `GovernmentRates_AreEditableBySupervisorOnlyAndApplyToTheirCompanyOnly` |
| AC-2 | `CompanyDeduction_IsVisibleAndAppliedOnlyInItsOwnCompany`, `SelectedEligibility_RejectsEmployeesFromAnotherCompany` |
| AC-3 | `GovernmentRates_AreEditableBySupervisorOnlyAndApplyToTheirCompanyOnly` |
| AC-4 | `Settings_ArePerCompanyDatedAndValidated`, `ItemChange_AppliesFromItsDateAndKeepsEarlierVersion` |
| AC-5 | `MissingGovernmentRates_BlockPayrollInsteadOfDeductingZero` |
| AC-6 | `PremiumPayTests`, `Holidays_ApplyOnlyToTheCompanyThatAddedThem` |
| AC-7 | `Punches_BecomeLateUndertimeOvertimeHalfDayAbsentOrUnconfirmed`, `AttendanceImportTests` |
| AC-8 | `Payroll_MovesFromOpenToApprovedToReleased_AndIsThenFinal`, `ApprovedPayroll_KeepsItsAmountsWhenSalaryRulesAndNamesChange` |
| AC-9, AC-10 | `Attendance_MustBeConfirmedBeforeApproval_AndIsLockedAfter` |
| AC-11 | `Loan_BalanceGoesDownOnlyWhenPayrollIsReleased_UntilItIsPaid` |
| AC-12 | `ManualEdits_AreSavedUsedAtApprovalAndCanBeCleared` |
| AC-13 | `ThirteenthMonth_IsBasicPayEarnedInApprovedPayrollsDividedByTwelve` |
| AC-14 | Partly automated; use the manual step for the full list |
| AC-15 | Manual step only |
