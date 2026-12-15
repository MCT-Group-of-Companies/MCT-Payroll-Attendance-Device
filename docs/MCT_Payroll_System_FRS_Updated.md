# Functional Requirements Specification (FRS) – MCT Payroll System

> **Revision note:** This version clarifies and adds requirements identified during the database schema review. Existing requirement IDs are retained; new requirements use new IDs. The document does not add employee salary-history requirements, attendance-source classifications, attendance correction-history requirements, or a separate payroll status-history requirement.


## 1. Employee Management

**FR-EMP-001 – Employee Profile Management**\
The system shall allow authorized users to create, view, update, and manage employee personal information, including employee ID, full name, date of birth, gender, contact information, and address.

**FR-EMP-002 – Employee Information Management**\
The system shall allow authorized users to manage employee employment information, including assigned company, department, position, and date hired.

**FR-EMP-003 – Salary and Compensation Information**\
The system shall allow authorized users to record and manage employee salary and compensation information, including basic salary, salary type (monthly or daily), and applicable allowances. Monthly salary shall be the default salary type for newly created employee records.

**FR-EMP-004 – Employee Status Management**\
The system shall allow authorized users to manage employee employment status, including Active, Inactive, Resigned, and Terminated.

**FR-EMP-005 – Employee Record Retrieval**\
The system shall allow authorized users to search, filter, and retrieve employee records based on employee ID, name, company, department, and employment status.

**FR-EMP-006 – Employee Salary Type Identification**\
The system shall identify whether an employee is paid on a monthly or daily rate and apply the corresponding salary computation rules during payroll processing.

**FR-EMP-007 – Unique Employee Identification**\\
The system shall maintain a unique employee ID for each employee across all MCT companies. An employee transferring to another MCT company shall retain the same employee ID and employee record.



## 2. Attendance and Timekeeping

**FR-ATT-001 – Attendance File Import**\
The system shall allow authorized users to upload and import employee attendance records from supported Excel files.

**FR-ATT-002 – Automatic Attendance Data Extraction**\
The system shall automatically extract employee information and daily attendance summary records from uploaded Excel files based on the supported file format and structure.

**FR-ATT-003 – Employee Identification and Attendance Matching**\
The system shall match imported attendance records with existing employee records using unique employee identifiers.

**FR-ATT-004 – Attendance Record Validation**\
The system shall validate imported attendance records and identify missing employee information, unmatched employee records, duplicate entries, invalid dates, incomplete data, and other discrepancies.

**FR-ATT-005 – Total Days Worked Calculation**\
The system shall automatically calculate the total number of days worked by each employee within the selected payroll period based on validated attendance records.

**FR-ATT-006 – Absence Calculation**\
The system shall calculate employee absences based on imported attendance summaries, declared attendance, and applicable attendance schedules.

**FR-ATT-007 – Undertime Calculation**\
The system shall calculate employee undertime based on imported attendance summaries and configured payroll rules.

**FR-ATT-008 – Overtime Calculation**\
The system shall calculate employee overtime based on imported attendance summaries and configured overtime rules.

**FR-ATT-009 – Attendance Record Adjustment and Correction**\
The system shall allow authorized users to manually adjust and correct attendance records when necessary.

**FR-ATT-010 – Attendance Record Retrieval**\
The system shall allow authorized users to view and search attendance records based on employee, company, and payroll period.

**FR-ATT-011 – Attendance Summary Review**\
The system shall provide an attendance summary for review, including days worked, absences, overtime, and undertime before payroll generation or finalization.

**FR-ATT-012 – Projected Attendance Entry**\
The system shall allow authorized users to record an employee's expected presence or absence for future dates within the current payroll period.

**FR-ATT-013 – Automatic Attendance Counting**\
The system shall include declared projected attendance when calculating estimated days worked, absences, and other attendance-related values for payroll computation before the payroll period ends.

**FR-ATT-014 – Projected Attendance Identification**\
The system shall distinguish projected attendance records from actual attendance records to ensure that estimated attendance is not treated as confirmed attendance.

**FR-ATT-015 – Unconfirmed Attendance Identification**\
The system shall automatically identify upcoming dates without declared attendance as Unconfirmed and flag them for HR / Payroll Officer review before payroll distribution. The system shall not automatically classify unconfirmed attendance as Present or Absent.

**FR-ATT-016 – Projected Attendance Reconciliation**\
The system shall allow authorized users to reconcile projected attendance with actual attendance records when available. Differences shall be reflected in attendance records and payroll computations before distribution.

**FR-ATT-018 – Original Attendance File Retention**\\
The system shall retain the original Excel attendance file uploaded by an authorized user and allow authorized users to retrieve it for reference. The original uploaded file shall remain available even when attendance entries extracted from it are corrected in the system.

**FR-ATT-019 – Duplicate Attendance File Detection**\\
The system shall detect when an identical attendance file has already been uploaded and notify the user before processing it again, to help prevent duplicate attendance imports.

**FR-ATT-017 – Post-Distribution Attendance Adjustment**\
The system shall record attendance discrepancies discovered after payroll distribution and include the resulting salary difference, whether an increase or decrease, as an adjustment in the next applicable payroll period without modifying the original distributed payroll.



## 3. Payroll Processing

**FR-PAY-001 – Payroll Period Management**\
The system shall support twice-monthly payroll periods consisting of the first period (1st to 15th day of the month) and the second period (16th day to the last day of the month). Salary releases shall be scheduled every 15th and at the end of each month.

**FR-PAY-002 – Payroll Generation**\
The system shall automatically generate payroll based on employee information, salary type, imported attendance, projected attendance, configured salary rules, applicable deductions and contributions, and approved adjustments.

**FR-PAY-003 – Basic Salary Computation**\
The system shall calculate basic salary based on the employee's salary type. Monthly-rate employees shall follow configured monthly salary computation rules, while daily-rate employees shall be calculated using the applicable daily rate multiplied by payable days.

**FR-PAY-004 – Allowance Computation**\
The system shall calculate applicable employee allowances based on configured allowance rules and eligibility.

**FR-PAY-005 – Gross Salary Computation**\
The system shall calculate gross salary by combining basic salary, applicable allowances, overtime pay, and other earnings.

**FR-PAY-006 – Deductions Computation**\
The system shall calculate applicable employee deductions, including government contributions, withholding tax, employee loans, cash advances, historical deductions, and other company deductions, based on configured rules and schedules.

**FR-PAY-007 – Net Salary Computation**\
The system shall calculate the employee's net salary by subtracting applicable employee deductions from gross salary.

**FR-PAY-008 – Payroll Review**\
The system shall allow the HR / Payroll Officer to review generated payroll records, including employee earnings, deductions, contributions, attendance, and net salary before approval.

**FR-PAY-009 – Payroll Recalculation**\
The system shall allow authorized users to recalculate payroll before distribution whenever attendance records, projected attendance, salary information, deductions, contributions, or adjustments are modified.

**FR-PAY-010 – Payroll Approval**\
The system shall allow the authorized HR / Payroll Officer to approve payroll after reviewing its accuracy and completeness. Approval shall be recorded separately from payroll distribution and shall not permanently lock the payroll.

**FR-PAY-011 – Payroll Distribution**\
The system shall allow an authorized HR / Payroll Officer to manually mark an approved payroll as Distributed using the "Mark as Distributed" action after salary has been released or provided to the employees.

**FR-PAY-012 – Payroll Locking**\
The system shall permanently lock payroll records once their status has been changed to Distributed. Distributed payroll records, including their associated employee payroll details, earnings, deductions, and computation information, shall no longer be editable, recalculable, reopenable, or deletable by any user through normal system operations. Payslips generated from distributed payroll shall also retain the original distributed payroll information.

**FR-PAY-013 – Payroll Editability**\
The system shall allow appropriately authorized users to edit and adjust payroll records as long as the payroll has not yet been distributed. If an approved payroll is modified, its approval shall be invalidated and the payroll shall return to the For Review status for another review and approval before distribution.

**FR-PAY-014 – Payroll Status Tracking**\
The system shall maintain and display the current status of each payroll record throughout the payroll processing workflow. The system shall support the following four payroll statuses:

- **Draft** – The payroll has been generated or prepared but has not yet been submitted for review. Authorized users may edit, adjust, and recalculate the payroll while it remains in this status.
- **For Review** – The payroll has been submitted for checking by the authorized HR / Payroll Officer. The payroll remains editable by appropriately authorized users while under review. If changes are made, the payroll shall remain subject to review before approval.
- **Approved** – The payroll has been reviewed and approved by the authorized HR / Payroll Officer. Approval confirms that the payroll is ready for distribution but does not permanently lock the payroll. The payroll may still be edited by appropriately authorized users before distribution. Any modification to an approved payroll shall invalidate its previous approval and return its status to For Review, requiring another review and approval.
- **Distributed** – The payroll has been released or provided to employees and manually marked as Distributed by an authorized HR / Payroll Officer through the "Mark as Distributed" action. Once this status is assigned, the payroll shall be permanently locked and shall no longer be editable, recalculable, reopenable, or deletable through normal system operations.

The system shall enforce the following payroll status workflow:

**Draft → For Review → Approved → Distributed**

The system shall ensure that payroll distribution can only be performed after approval. Approval and distribution shall be treated as separate actions, and only the Distributed status shall trigger permanent payroll locking.

**FR-PAY-015 – Payroll Distribution Date and Tracking**\
The system shall record the distribution date, responsible user, company, and corresponding payroll period whenever a payroll is marked as Distributed.

**FR-PAY-016 – Payroll Historical Record Preservation**\
The system shall preserve distributed payroll records and their corresponding computation details for historical reference and auditing.

**FR-PAY-019 – Payroll Salary Basis Preservation**\\
The system shall retain the employee's salary type and the salary rate used during each payroll computation as part of the corresponding payroll record. Subsequent changes to an employee's salary information shall not change the salary basis or computed amounts of previously generated payroll records.

**FR-PAY-017 – Post-Distribution Payroll Adjustment**\
The system shall allow authorized users to record salary adjustments resulting from discrepancies or corrections discovered after payroll distribution. Such adjustments, whether positive or negative, shall be included in the next applicable payroll period without modifying the original distributed payroll.

**FR-PAY-018 – Unconfirmed Attendance Review**\
The system shall identify payroll records containing Unconfirmed attendance and require HR / Payroll Officer review and resolution before distribution. The system shall not automatically treat unconfirmed attendance as confirmed attendance.



## 4. Deductions and Contributions

**FR-DED-001 – SSS Contribution Computation**\
The system shall calculate employee SSS contributions based on applicable contribution rates, salary information, and configured deduction schedules.

**FR-DED-002 – PhilHealth Contribution Computation**\
The system shall calculate employee PhilHealth contributions based on applicable contribution rates, salary information, and configured deduction schedules.

**FR-DED-003 – Pag-IBIG Contribution Computation**\
The system shall calculate employee Pag-IBIG contributions based on applicable contribution rates, salary information, and configured deduction schedules.

**FR-DED-004 – Withholding Tax Computation**\
The system shall calculate employee withholding tax based on applicable tax rules, taxable compensation, and effective tax tables.

**FR-DED-005 – Employee Loan Management**\
The system shall allow authorized users to record and manage employee loans, including loan amount, outstanding balance, repayment terms, and repayment schedules.

**FR-DED-006 – Employee Loan Deduction**\
The system shall automatically deduct applicable employee loan repayments from payroll based on the configured repayment schedule and remaining loan balance.

**FR-DED-007 – Cash Advance Management**\
The system shall allow authorized users to record and manage employee cash advances, including advance amount, date issued, repayment arrangements, and outstanding balance.

**FR-DED-008 – Cash Advance Deduction**\
The system shall automatically deduct applicable cash advance repayments from payroll based on the configured repayment arrangements.

**FR-DED-009 – Other Company Deductions**\
The system shall allow authorized users to record and manage other company-related employee deductions, including their amounts, applicable schedules, and outstanding balances when applicable.

**FR-DED-010 – Employer Contribution Computation**\
The system shall separately calculate employer contributions for SSS, PhilHealth, and Pag-IBIG. Employer contributions shall not be deducted from the employee's net salary.

**FR-DED-011 – Contribution and Deduction Records**\
The system shall maintain records of employee deductions and employer contributions, including deduction type, amount, applicable payroll period, and deduction date.

**FR-DED-012 – Individual Deduction Scheduling**\
The system shall allow authorized users to configure individual deduction schedules for SSS, PhilHealth, Pag-IBIG, withholding tax, employee loans, cash advances, and other company deductions. Each deduction type shall have its own configurable payroll frequency or applicable cutoff schedule rather than following one fixed schedule for all deductions.

**FR-DED-013 – Historical and Advance Period Deduction**\
The system shall allow authorized users to assign a deduction to a payroll period different from the period in which the original obligation was incurred or recorded. For example, an obligation recorded in October 2026 may be scheduled for deduction from the December 2026 payroll.

**FR-DED-014 – Deduction Reference Period Tracking**\
The system shall maintain the original reference period, scheduled deduction period, deduction amount, and remaining balance of each applicable deduction. The system shall prevent the same scheduled deduction from being deducted more than once.

**FR-DED-015 – Deduction Schedule Management**\
The system shall allow authorized users to modify, suspend, or update deduction arrangements and schedules, subject to access permissions and payroll distribution restrictions.



## 5. Payslip Management

**FR-PS-001 – Individual Payslip Generation**\
The system shall generate individual employee payslips based on approved or distributed payroll records.

**FR-PS-002 – Payroll Breakdown**\
The system shall display a detailed payroll breakdown in each payslip, including basic salary, allowances, overtime pay, gross salary, deductions, contributions, and net salary.

**FR-PS-003 – Payslip Download**\
The system shall allow authorized users to download generated employee payslips.

**FR-PS-004 – Payslip Printing**\
The system shall allow authorized users to print individual employee payslips.

**FR-PS-005 – Payslip History**\
The system shall maintain historical payslip records for employees, allowing authorized users to retrieve payslips from previous payroll periods.

**FR-PS-006 – Payslip Distribution Status**\
The system shall associate each payslip with its corresponding payroll status and ensure that a payslip generated from a distributed payroll cannot be modified in a way that changes the original distributed payroll information.



## 6. Payroll Configuration

**FR-CON-001 – Salary Computation Rules**\
The system shall allow authorized users to configure salary computation rules for monthly-rate and daily-rate employees.

**FR-CON-002 – Payroll Schedules and Periods**\
The system shall allow authorized users to configure payroll schedules and periods, including the first and second payroll cutoffs and their corresponding salary release schedules.

**FR-CON-003 – Overtime, Late, and Undertime Rates**\
The system shall allow authorized users to configure applicable overtime, late, and undertime computation rates.

**FR-CON-004 – Allowance Configuration**\
The system shall allow authorized users to configure employee allowances, including allowance types, amounts, eligibility, and applicable computation rules.

**FR-CON-010 – Allowance Effective Period**\\
The system shall allow authorized users to define an effective start date and, where applicable, an effective end date for each employee allowance. The system shall apply an allowance only to payroll periods in which the allowance is effective.

**FR-CON-005 – Deduction and Contribution Rates**\
The system shall allow authorized users to configure applicable employee and employer contribution rates, deduction rules, and related schedules.

**FR-CON-006 – Tax Computation Settings**\
The system shall allow authorized users to configure withholding tax computation settings based on applicable tax rules and effective tax tables.

**FR-CON-007 – Configuration Effective Dates**\
The system shall support effective dates for payroll configurations to ensure that the appropriate salary, deduction, contribution, and tax rules are applied to the corresponding payroll periods.

**FR-CON-008 – Individual Deduction Frequency Configuration**\
The system shall allow authorized users to configure the deduction frequency and applicable payroll cutoff separately for each deduction type.

**FR-CON-009 – Payroll Configuration History**\
The system shall maintain a history of payroll configuration changes, including previous values, updated values, effective dates, and the user responsible for each modification.



## 7. User Management

**FR-USER-001 – User Account Management**\
The system shall allow authorized administrators to create, view, update, and deactivate user accounts.

**FR-USER-002 – Role Management**\
The system shall allow authorized administrators to create and manage user roles according to the responsibilities assigned to each role.

**FR-USER-003 – Permission Management**\
The system shall allow authorized administrators to assign and manage permissions for each user role.

**FR-USER-004 – Access Control**\
The system shall restrict access to system modules and functions based on the user's assigned role, permissions, and company assignment.

**FR-USER-005 – User Activity Logs**\
The system shall record user activities and actions performed within the system for monitoring and auditing purposes.



## 8. Company Management

**FR-COMP-001 – Company Profile Management**\
The system shall allow authorized administrators to create, view, and manage company profiles.

**FR-COMP-002 – Company Assignment**\
The system shall allow authorized administrators to assign one or more MCT companies to a user account.

**FR-COMP-003 – Employee-to-Company Assignment**\
The system shall allow authorized administrators to assign each employee to only one MCT company at a time. The employee's current company assignment shall be maintained on the employee record. When an employee is transferred, the system shall update the current company assignment while preserving the transfer details in the Audit Trail. Employee attendance and payroll records shall be associated with the company applicable to the relevant records.

**FR-COMP-005 – Employee Company Transfer**\
The system shall allow authorized administrators to transfer an employee from one MCT company to another without creating a new employee record or changing the employee's existing Employee ID. The system shall update the employee's current company assignment while preserving the previous company, new company, transfer effective date, date and time of the transfer, and the user responsible through the Audit Trail. Each employee shall remain assigned to only one MCT company at a time.

**FR-COMP-004 – Company-Based Payroll Records**\
The system shall organize and maintain payroll records according to their corresponding MCT companies and restrict access based on authorized company assignments.



## 9. Reports and Analytics

**FR-REP-001 – Payroll Report Generation**\
The system shall generate payroll reports containing employee salary information, gross salary, deductions, contributions, and net salary based on the selected company and payroll period.

**FR-REP-002 – Payroll Data Export**\
The system shall allow authorized users to download payroll reports and data in Excel and PDF formats.

**FR-REP-003 – Report Filtering**\
The system shall allow authorized users to filter reports based on company, employee, and payroll period.

**FR-REP-004 – Attendance Reports**\
The system shall generate attendance reports containing employee days worked, absences, overtime, and undertime.

**FR-REP-005 – Deduction and Contribution Reports**\
The system shall generate reports containing employee deductions and employer contributions for the selected company and payroll period.

**FR-REP-006 – Report Download Restriction**\
The system shall provide report outputs through downloadable Excel and PDF files only. Direct printing of reports shall not be supported.



## 10. Audit Trail

**FR-AUD-001 – Audit Log Recording**\
The system shall automatically record user activities, including the user responsible, action performed, affected record, and date and time of the activity.

**FR-AUD-002 – Record Modification Tracking**\
The system shall record changes made to employee, attendance, payroll, deduction, contribution, and payroll configuration records, including their previous and updated values.

**FR-AUD-003 – Audit Log Retrieval**\
The system shall allow authorized users to retrieve and filter audit logs based on user, action, module, and date.

**FR-AUD-004 – Audit Log Protection**\
The system shall restrict unauthorized modification or deletion of audit logs.

**FR-AUD-005 – Payroll Distribution Audit**\
The system shall record payroll distribution activities, including the payroll period, company, responsible HR / Payroll Officer, distribution date, and affected payroll records.

**FR-AUD-006 – Payroll Locking Audit**\
The system shall record the locking of payroll records upon distribution, including the user responsible and the date and time of the action.

**FR-AUD-007 – Post-Distribution Adjustment Audit**\
The system shall record post-distribution payroll adjustments, including the original payroll period, adjustment reference, adjustment amount, whether the adjustment increases or decreases employee pay, and the user responsible.