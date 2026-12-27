-- =====================================================================
-- MCT Payroll System - Migration: v10 -> v11 (Employee deductions and contributions)
--   * each employee has their own SSS, PhilHealth, Pag-IBIG, and tax setting in each company
--   * every loan belongs to one company, and a cash bond can be returned
--   * payroll details keep the pay that tax was computed on
-- Idempotent single-transaction migration for existing v10 databases. The EF Core migration
-- EmployeeDeductionSettings makes the same changes, so run one or the other.
--
-- BEFORE RUNNING: run v10_to_v11_review.sql and settle its lists with payroll, approve past cutoffs that were
-- already paid, back up the database, and close the app on every computer. The old app writes to employee_benefits,
-- which the new one does not read. That table stays as a backup until one full month of payrolls has passed.
-- =====================================================================

BEGIN;

-- 1. New structure.
CREATE TABLE IF NOT EXISTS employee_deduction_settings (
    setting_id      BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_id     BIGINT        NOT NULL REFERENCES employees(employee_id) ON DELETE CASCADE,
    company_id      BIGINT        NOT NULL REFERENCES companies(company_id) ON DELETE CASCADE,
    deduction_type  VARCHAR(50)   NOT NULL,
    mode            VARCHAR(50)   NOT NULL,          -- for TAX: COMPANY_RATE = tax table, NOT_ENROLLED = exempt
    custom_amount   NUMERIC(15,2),                   -- monthly amount, only with CUSTOM
    updated_by      BIGINT        REFERENCES employees(employee_id) ON DELETE SET NULL,
    created_at      TIMESTAMPTZ   NOT NULL DEFAULT now(),
    updated_at      TIMESTAMPTZ   NOT NULL DEFAULT now(),
    CONSTRAINT ck_employee_deduction_settings_type CHECK (deduction_type IN ('SSS','PHILHEALTH','PAGIBIG','TAX')),
    CONSTRAINT ck_employee_deduction_settings_mode CHECK (mode IN ('COMPANY_RATE','CUSTOM','NOT_ENROLLED')),
    CONSTRAINT ck_employee_deduction_settings_amount CHECK (
        (mode = 'CUSTOM' AND custom_amount IS NOT NULL AND custom_amount > 0) OR (mode <> 'CUSTOM' AND custom_amount IS NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_employee_deduction_settings_type
    ON employee_deduction_settings (employee_id, company_id, deduction_type);
CREATE INDEX IF NOT EXISTS ix_employee_deduction_settings_company ON employee_deduction_settings (company_id);
CREATE INDEX IF NOT EXISTS ix_employee_deduction_settings_updated_by ON employee_deduction_settings (updated_by);

-- Supabase exposes public tables through its API; with RLS on and no policies only the app's owner role has access.
ALTER TABLE employee_deduction_settings ENABLE ROW LEVEL SECURITY;

DROP TRIGGER IF EXISTS trg_employee_deduction_settings_updated_at ON employee_deduction_settings;
CREATE TRIGGER trg_employee_deduction_settings_updated_at BEFORE UPDATE ON employee_deduction_settings
    FOR EACH ROW EXECUTE FUNCTION set_updated_at();

ALTER TABLE employee_deductions ADD COLUMN IF NOT EXISTS company_id      BIGINT REFERENCES companies(company_id) ON DELETE CASCADE;
ALTER TABLE employee_deductions ADD COLUMN IF NOT EXISTS returned_amount NUMERIC(15,2);
ALTER TABLE employee_deductions ADD COLUMN IF NOT EXISTS returned_on     DATE;
ALTER TABLE employee_deductions ADD COLUMN IF NOT EXISTS returned_by     BIGINT REFERENCES employees(employee_id) ON DELETE SET NULL;
ALTER TABLE employee_deductions ADD COLUMN IF NOT EXISTS return_note     VARCHAR(250);
CREATE INDEX IF NOT EXISTS ix_employee_deductions_company_status ON employee_deductions (company_id, status);
CREATE INDEX IF NOT EXISTS ix_employee_deductions_returned_by ON employee_deductions (returned_by);

-- Older databases limit the status with an unnamed rule that does not know RETURNED.
DO $$
DECLARE old RECORD;
BEGIN
    FOR old IN
        SELECT conname FROM pg_constraint
        WHERE contype = 'c' AND conrelid = 'employee_deductions'::regclass
          AND pg_get_constraintdef(oid) LIKE '%status%'
    LOOP
        EXECUTE format('ALTER TABLE employee_deductions DROP CONSTRAINT %I', old.conname);
    END LOOP;
END $$;
ALTER TABLE employee_deductions ADD CONSTRAINT ck_employee_deductions_status
    CHECK (status IN ('ACTIVE','SUSPENDED','PAID','CANCELLED','RETURNED'));

-- Empty means the payroll was saved before this column existed.
ALTER TABLE payroll_details ADD COLUMN IF NOT EXISTS taxable_income NUMERIC(15,2);

-- 2. Data carried over.
-- Settings for each regular employee in each company they are linked to.
--   Unticked contribution: not enrolled. Ticked with 0: company rate. Ticked with an amount: that amount.
--   Tax follows the tax table unless one company alone can use the typed amount.
--   Someone with an active company is not enrolled through a closed one, so reopening it enrolls nobody twice.
INSERT INTO employee_deduction_settings (employee_id, company_id, deduction_type, mode, custom_amount, created_at, updated_at)
SELECT x.employee_id, x.company_id, x.deduction_type, x.mode, CASE WHEN x.mode = 'CUSTOM' THEN x.amount END, now(), now()
FROM (
    SELECT l.employee_id, l.company_id, t.deduction_type, t.amount,
           CASE
               WHEN t.deduction_type = 'TAX' THEN
                   CASE WHEN COALESCE(t.ticked, FALSE) AND t.amount > 0
                             AND ((l.active_links = 1 AND l.is_active) OR (l.active_links = 0 AND l.links = 1))
                        THEN 'CUSTOM' ELSE 'COMPANY_RATE' END
               WHEN NOT COALESCE(t.ticked, FALSE) OR (l.active_links > 0 AND NOT l.is_active) THEN 'NOT_ENROLLED'
               WHEN t.amount > 0 THEN 'CUSTOM'
               ELSE 'COMPANY_RATE'
           END AS mode
    FROM (
        SELECT e.employee_id, c.company_id, c.is_active,
               count(*) OVER (PARTITION BY e.employee_id) AS links,
               count(*) FILTER (WHERE c.is_active) OVER (PARTITION BY e.employee_id) AS active_links
        FROM employees e
        JOIN employee_companies ec ON ec.employee_id = e.employee_id
        JOIN companies c ON c.company_id = ec.company_id
        WHERE e.role = 'EMPLOYEE') l
    LEFT JOIN employee_benefits b ON b.employee_id = l.employee_id
    CROSS JOIN LATERAL (VALUES
        ('SSS', b.has_sss, b.sss_amount),
        ('PHILHEALTH', b.has_philhealth, b.philhealth_amount),
        ('PAGIBIG', b.has_pagibig, b.pagibig_amount),
        ('TAX', b.has_withholding_tax, b.withholding_tax_amount)) AS t(deduction_type, ticked, amount)) x
ON CONFLICT (employee_id, company_id, deduction_type) DO NOTHING;

-- The company that collects each loan: the one whose cutoff it starts in, else the last payroll that booked it,
-- else the employee's first company. A loan with no match stays empty, is not deducted, and is on the review list.
UPDATE employee_deductions d
SET company_id = COALESCE(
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
    (SELECT min(ec.company_id) FROM employee_companies ec WHERE ec.employee_id = d.employee_id))
WHERE d.company_id IS NULL;

-- 3. Cash bonds.
INSERT INTO payroll_item_types (item_code, item_name, category, frequency, is_active, created_at, updated_at)
VALUES ('CASH_BOND', 'Cash Bond', 'DEDUCTION', 'EVERY_PERIOD', TRUE, now(), now())
ON CONFLICT (item_code) DO NOTHING;

COMMIT;
