-- =====================================================================
-- MCT Payroll System - Lists to settle with payroll before v12_to_v13_employee_deductions.sql
-- Read only. Changes nothing, and refuses to if something here ever tried.
-- Run it BEFORE the update. Settle every list first: some employees will see a deduction for the first time.
-- =====================================================================

BEGIN READ ONLY;

-- 1. Deductions that will START. These were ticked with 0, so nothing was deducted. From the next open payroll the
--    company rate is deducted, and the employer pays its share. Untick any that should not start, and tell the others.
SELECT c.company_name, e.employee_code, e.employee_name, t.deduction AS will_start, s.basic_salary AS daily_rate
FROM employees e
JOIN employee_benefits b ON b.employee_id = e.employee_id
JOIN employee_companies ec ON ec.employee_id = e.employee_id
JOIN companies c ON c.company_id = ec.company_id
LEFT JOIN employee_salaries s ON s.employee_id = e.employee_id
CROSS JOIN LATERAL (VALUES
    ('SSS', b.has_sss, b.sss_amount), ('PhilHealth', b.has_philhealth, b.philhealth_amount),
    ('Pag-IBIG', b.has_pagibig, b.pagibig_amount)) AS t(deduction, ticked, amount)
WHERE e.role = 'EMPLOYEE' AND e.status = 'ACTIVE' AND c.is_active AND t.ticked AND t.amount = 0
ORDER BY c.company_name, e.employee_name, t.deduction;

-- 2. Typed tax amounts. With one active company the typed amount replaces the tax table.
--    With several, the tax table stays, so the amount is not charged by each company. Enter it in one company afterwards.
SELECT e.employee_code, e.employee_name, b.withholding_tax_amount AS typed_monthly_tax,
       string_agg(c.company_name, ', ' ORDER BY c.company_name) AS active_companies,
       CASE WHEN count(*) = 1 THEN 'Changes from the tax table to the typed amount'
            ELSE 'Stays on the tax table. Check this person' END AS what_happens
FROM employees e
JOIN employee_benefits b ON b.employee_id = e.employee_id
JOIN employee_companies ec ON ec.employee_id = e.employee_id
JOIN companies c ON c.company_id = ec.company_id AND c.is_active
WHERE e.role = 'EMPLOYEE' AND b.has_withholding_tax AND b.withholding_tax_amount > 0
GROUP BY e.employee_id, e.employee_code, e.employee_name, b.withholding_tax_amount
ORDER BY count(*) DESC, e.employee_name;

-- 3. Contributions deducted by more than one company. Nobody is dropped by a guess: every enrollment is kept, and the
--    payroll row shows a note until one company is left. Decide with payroll which company should keep each one.
SELECT e.employee_code, e.employee_name, t.deduction,
       string_agg(c.company_name, ', ' ORDER BY c.company_name) AS deducted_by
FROM employees e
JOIN employee_benefits b ON b.employee_id = e.employee_id
JOIN employee_companies ec ON ec.employee_id = e.employee_id
JOIN companies c ON c.company_id = ec.company_id AND c.is_active
CROSS JOIN LATERAL (VALUES
    ('SSS', b.has_sss), ('PhilHealth', b.has_philhealth), ('Pag-IBIG', b.has_pagibig)) AS t(deduction, ticked)
WHERE e.role = 'EMPLOYEE' AND t.ticked
GROUP BY e.employee_id, e.employee_code, e.employee_name, t.deduction
HAVING count(*) > 1
ORDER BY e.employee_name, t.deduction;

-- 4. Old Cash bond and Others amounts. They were never deducted and are NOT carried over.
--    Enter the ones that are real as a cash bond, a named amount, or a company category.
SELECT e.employee_code, e.employee_name,
       CASE WHEN b.has_cash_bond THEN b.cash_bond_amount END AS cash_bond,
       CASE WHEN b.has_others THEN b.others_amount END AS others
FROM employees e
JOIN employee_benefits b ON b.employee_id = e.employee_id
WHERE e.role = 'EMPLOYEE' AND ((b.has_cash_bond AND b.cash_bond_amount > 0) OR (b.has_others AND b.others_amount > 0))
ORDER BY e.employee_name;

-- 5. Loans that need a look: those with no company to go to (they stop being deducted), and every open loan of someone in
--    several companies, with the company it will be given. The other companies stop deducting it.
WITH given AS (
    SELECT d.*, COALESCE(
        (SELECT p.company_id FROM payroll_periods p WHERE p.payroll_period_id = d.first_deduction_period_id),
        (SELECT pr.company_id
         FROM deduction_schedules s
         JOIN payroll_items i ON i.schedule_id = s.schedule_id
         JOIN payroll_details pd ON pd.payroll_detail_id = i.payroll_detail_id
         JOIN payrolls pr ON pr.payroll_id = pd.payroll_id
         JOIN payroll_periods pp ON pp.payroll_period_id = pr.payroll_period_id
         WHERE s.deduction_id = d.deduction_id
         ORDER BY pp.start_date DESC, pr.payroll_id DESC
         LIMIT 1),
        (SELECT min(ec.company_id) FROM employee_companies ec WHERE ec.employee_id = d.employee_id)) AS new_company_id
    FROM employee_deductions d)
SELECT e.employee_code, e.employee_name, t.item_name AS type, g.remarks AS description, g.balance, g.status,
       COALESCE(c.company_name, 'NO COMPANY FOUND. It will not be deducted') AS will_be_deducted_by,
       (SELECT string_agg(o.company_name, ', ' ORDER BY o.company_name)
        FROM employee_companies ec JOIN companies o ON o.company_id = ec.company_id
        WHERE ec.employee_id = e.employee_id) AS all_companies
FROM given g
JOIN employees e ON e.employee_id = g.employee_id
JOIN payroll_item_types t ON t.item_type_id = g.item_type_id
LEFT JOIN companies c ON c.company_id = g.new_company_id
WHERE g.status IN ('ACTIVE','SUSPENDED')
  AND (g.new_company_id IS NULL
       OR (SELECT count(*) FROM employee_companies ec WHERE ec.employee_id = g.employee_id) > 1)
ORDER BY g.new_company_id IS NOT NULL, e.employee_name, g.deduction_id;

ROLLBACK;
