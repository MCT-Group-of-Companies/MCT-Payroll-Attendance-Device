-- =====================================================================
-- MCT Payroll System - Migration: v6 -> v7 (Per-company payroll configuration)
--   * settings, schedules, allowance and deduction categories belong to one company
--   * government rates (contribution_rates, tax_brackets) stay shared
-- Idempotent single-transaction migration for existing v6 databases.
-- =====================================================================

BEGIN;

-- 1. Company ownership. NULL = shared/built-in row.
ALTER TABLE payroll_item_types ADD COLUMN IF NOT EXISTS company_id BIGINT REFERENCES companies(company_id) ON DELETE CASCADE;
ALTER TABLE payroll_settings   ADD COLUMN IF NOT EXISTS company_id BIGINT REFERENCES companies(company_id) ON DELETE CASCADE;
ALTER TABLE payroll_periods    ADD COLUMN IF NOT EXISTS company_id BIGINT REFERENCES companies(company_id) ON DELETE SET NULL;

ALTER TABLE payroll_settings DROP CONSTRAINT IF EXISTS payroll_settings_setting_key_effective_from_key;
ALTER TABLE payroll_periods  DROP CONSTRAINT IF EXISTS payroll_periods_period_year_period_month_cutoff_key;
CREATE UNIQUE INDEX IF NOT EXISTS ux_payroll_settings_company_key
    ON payroll_settings (company_id, setting_key, effective_from);
CREATE UNIQUE INDEX IF NOT EXISTS ux_payroll_periods_company_cutoff
    ON payroll_periods (company_id, period_year, period_month, cutoff);
CREATE INDEX IF NOT EXISTS ix_payroll_item_types_company ON payroll_item_types (company_id);

-- 2. Dated company rules for allowances, deductions, and contribution schedules.
CREATE TABLE IF NOT EXISTS payroll_item_rules (
    rule_id         BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    company_id      BIGINT        NOT NULL REFERENCES companies(company_id) ON DELETE CASCADE,
    item_type_id    BIGINT        NOT NULL REFERENCES payroll_item_types(item_type_id) ON DELETE CASCADE,
    frequency       VARCHAR(50)   NOT NULL DEFAULT 'EVERY_PERIOD'
                    CHECK (frequency IN ('EVERY_PERIOD','FIRST_CUTOFF','SECOND_CUTOFF')),
    calc_method     VARCHAR(50)   NOT NULL DEFAULT 'FIXED' CHECK (calc_method IN ('FIXED','PERCENT_BASIC')),
    amount          NUMERIC(15,4) NOT NULL DEFAULT 0 CHECK (amount >= 0),  -- pesos per payday, or fraction of basic pay
    eligibility     VARCHAR(50)   NOT NULL DEFAULT 'ALL' CHECK (eligibility IN ('ALL','MONTHLY','DAILY','SELECTED')),
    is_taxable      BOOLEAN       NOT NULL DEFAULT TRUE,
    effective_from  DATE          NOT NULL,
    effective_to    DATE,
    created_at      TIMESTAMPTZ   NOT NULL DEFAULT now(),
    updated_at      TIMESTAMPTZ   NOT NULL DEFAULT now(),
    UNIQUE (company_id, item_type_id, effective_from),
    CHECK (effective_to IS NULL OR effective_to >= effective_from)
);

CREATE TABLE IF NOT EXISTS payroll_item_rule_employees (
    rule_id      BIGINT NOT NULL REFERENCES payroll_item_rules(rule_id) ON DELETE CASCADE,
    employee_id  BIGINT NOT NULL REFERENCES employees(employee_id) ON DELETE CASCADE,
    PRIMARY KEY (rule_id, employee_id)
);

-- Supabase exposes public tables through its API; with RLS on and no policies only the app's owner role has access.
ALTER TABLE payroll_item_rules ENABLE ROW LEVEL SECURITY;
ALTER TABLE payroll_item_rule_employees ENABLE ROW LEVEL SECURITY;

DROP TRIGGER IF EXISTS trg_payroll_item_rules_updated_at ON payroll_item_rules;
CREATE TRIGGER trg_payroll_item_rules_updated_at BEFORE UPDATE ON payroll_item_rules
    FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 3. A company's own category can never be used by another company, whatever the application does.
CREATE OR REPLACE FUNCTION guard_item_type_company() RETURNS trigger AS $$
DECLARE
    type_company BIGINT;
    row_company  BIGINT;
BEGIN
    SELECT company_id INTO type_company FROM payroll_item_types WHERE item_type_id = NEW.item_type_id;
    IF type_company IS NULL THEN
        RETURN NEW;
    END IF;

    IF TG_TABLE_NAME = 'payroll_item_rules' THEN
        row_company := NEW.company_id;
    ELSIF TG_TABLE_NAME = 'payroll_items' THEN
        SELECT p.company_id INTO row_company
        FROM payroll_details d JOIN payrolls p ON p.payroll_id = d.payroll_id
        WHERE d.payroll_detail_id = NEW.payroll_detail_id;
    ELSE
        SELECT company_id INTO row_company FROM employees WHERE employee_id = NEW.employee_id;
    END IF;

    IF row_company IS DISTINCT FROM type_company THEN
        RAISE EXCEPTION 'Payroll item type % belongs to a different company', NEW.item_type_id;
    END IF;
    RETURN NEW;
END $$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS trg_payroll_item_rules_company ON payroll_item_rules;
CREATE TRIGGER trg_payroll_item_rules_company BEFORE INSERT OR UPDATE OF company_id, item_type_id ON payroll_item_rules
    FOR EACH ROW EXECUTE FUNCTION guard_item_type_company();
DROP TRIGGER IF EXISTS trg_payroll_items_company ON payroll_items;
CREATE TRIGGER trg_payroll_items_company BEFORE INSERT OR UPDATE OF item_type_id, payroll_detail_id ON payroll_items
    FOR EACH ROW EXECUTE FUNCTION guard_item_type_company();
DROP TRIGGER IF EXISTS trg_employee_allowances_company ON employee_allowances;
CREATE TRIGGER trg_employee_allowances_company BEFORE INSERT OR UPDATE OF item_type_id, employee_id ON employee_allowances
    FOR EACH ROW EXECUTE FUNCTION guard_item_type_company();
DROP TRIGGER IF EXISTS trg_employee_deductions_company ON employee_deductions;
CREATE TRIGGER trg_employee_deductions_company BEFORE INSERT OR UPDATE OF item_type_id, employee_id ON employee_deductions
    FOR EACH ROW EXECUTE FUNCTION guard_item_type_company();

-- Ownership of a category is permanent.
CREATE OR REPLACE FUNCTION guard_item_type_owner() RETURNS trigger AS $$
BEGIN
    IF NEW.company_id IS DISTINCT FROM OLD.company_id THEN
        RAISE EXCEPTION 'The owning company of a payroll item type cannot change';
    END IF;
    RETURN NEW;
END $$ LANGUAGE plpgsql;
DROP TRIGGER IF EXISTS trg_payroll_item_types_owner ON payroll_item_types;
CREATE TRIGGER trg_payroll_item_types_owner BEFORE UPDATE OF company_id ON payroll_item_types
    FOR EACH ROW EXECUTE FUNCTION guard_item_type_owner();

-- 4. Starting government rates. Only added when none exist; Supervisors maintain them afterwards.
-- SSS (from January 2025): 5% employee, 10% employer + EC (10, or 30 from a 15,000 salary credit).
-- Salary credits run from 5,000 to 35,000 in steps of 500.
INSERT INTO contribution_rates
    (contribution_type, salary_from, salary_to, rate_type, employee_share, employer_share, effective_from)
SELECT 'SSS',
       CASE WHEN msc = 5000 THEN 0 ELSE msc - 250 END,
       CASE WHEN msc = 35000 THEN NULL ELSE msc + 249.99 END,
       'FIXED',
       msc * 0.05,
       msc * 0.10 + CASE WHEN msc < 15000 THEN 10 ELSE 30 END,
       DATE '2025-01-01'
FROM generate_series(5000::numeric, 35000::numeric, 500::numeric) AS msc
WHERE NOT EXISTS (SELECT 1 FROM contribution_rates WHERE contribution_type = 'SSS');

-- PhilHealth: 5% shared equally, 10,000 floor, 100,000 ceiling.
INSERT INTO contribution_rates
    (contribution_type, salary_from, salary_to, rate_type, employee_share, employer_share, effective_from)
SELECT 'PHILHEALTH', v.* FROM (VALUES
    (0::numeric,      10000::numeric,    'FIXED',   250::numeric,   250::numeric,   DATE '2025-01-01'),
    (10000.01,        99999.99,          'PERCENT', 0.025,          0.025,          DATE '2025-01-01'),
    (100000,          NULL,              'FIXED',   2500,           2500,           DATE '2025-01-01')
) AS v
WHERE NOT EXISTS (SELECT 1 FROM contribution_rates WHERE contribution_type = 'PHILHEALTH');

-- Pag-IBIG (Circular 460): 2% each on up to 10,000; employee share is 1% at 1,500 and below.
INSERT INTO contribution_rates
    (contribution_type, salary_from, salary_to, rate_type, employee_share, employer_share, effective_from)
SELECT 'PAGIBIG', v.* FROM (VALUES
    (0::numeric,      1500::numeric,     'PERCENT', 0.01::numeric,  0.02::numeric,  DATE '2025-01-01'),
    (1500.01,         9999.99,           'PERCENT', 0.02,           0.02,           DATE '2025-01-01'),
    (10000,           NULL,              'FIXED',   200,            200,            DATE '2025-01-01')
) AS v
WHERE NOT EXISTS (SELECT 1 FROM contribution_rates WHERE contribution_type = 'PAGIBIG');

-- Withholding tax, semi-monthly table in force since January 2023.
INSERT INTO tax_brackets (pay_basis, bracket_from, bracket_to, base_tax, rate, effective_from)
SELECT 'SEMI_MONTHLY', v.* FROM (VALUES
    (0::numeric,      10416.99::numeric, 0::numeric,  0::numeric,   DATE '2023-01-01'),
    (10417,           16666.99,          0,           0.15,         DATE '2023-01-01'),
    (16667,           33332.99,          937.50,      0.20,         DATE '2023-01-01'),
    (33333,           83332.99,          4270.70,     0.25,         DATE '2023-01-01'),
    (83333,           333332.99,         16770.70,    0.30,         DATE '2023-01-01'),
    (333333,          NULL,              91770.70,    0.35,         DATE '2023-01-01')
) AS v
WHERE NOT EXISTS (SELECT 1 FROM tax_brackets WHERE pay_basis = 'SEMI_MONTHLY');

COMMIT;
