-- =====================================================================
-- MCT Payroll System - Migration: v8 -> v9 (Saved payrolls, holidays, rest days, night hours)
--   * holidays belong to one company
--   * employees have weekly rest days; attendance keeps its clock times and night minutes
--   * payroll details keep the basic pay earned (for 13th month) and the Supervisor's manual edits
-- Idempotent single-transaction migration for existing v8 databases. No existing value is changed.
-- =====================================================================

BEGIN;

-- 1. Holidays observed by each company.
CREATE TABLE IF NOT EXISTS holidays (
    holiday_id    BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    company_id    BIGINT       NOT NULL REFERENCES companies(company_id) ON DELETE CASCADE,
    holiday_date  DATE         NOT NULL,
    holiday_name  VARCHAR(100) NOT NULL,
    holiday_type  VARCHAR(50)  NOT NULL DEFAULT 'REGULAR' CHECK (holiday_type IN ('REGULAR','SPECIAL')),
    created_at    TIMESTAMPTZ  NOT NULL DEFAULT now(),
    updated_at    TIMESTAMPTZ  NOT NULL DEFAULT now(),
    UNIQUE (company_id, holiday_date)
);

-- Supabase exposes public tables through its API; with RLS on and no policies only the app's owner role has access.
ALTER TABLE holidays ENABLE ROW LEVEL SECURITY;

DROP TRIGGER IF EXISTS trg_holidays_updated_at ON holidays;
CREATE TRIGGER trg_holidays_updated_at BEFORE UPDATE ON holidays
    FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 2. Weekly rest days as bits: Sunday = 1, Monday = 2 ... Saturday = 64. 65 = Saturday and Sunday.
ALTER TABLE employees ADD COLUMN IF NOT EXISTS rest_days SMALLINT NOT NULL DEFAULT 65 CHECK (rest_days BETWEEN 0 AND 126);

-- 3. Clock times and night minutes.
ALTER TABLE attendance ADD COLUMN IF NOT EXISTS am_in         TIME;
ALTER TABLE attendance ADD COLUMN IF NOT EXISTS am_out        TIME;
ALTER TABLE attendance ADD COLUMN IF NOT EXISTS pm_in         TIME;
ALTER TABLE attendance ADD COLUMN IF NOT EXISTS pm_out        TIME;
ALTER TABLE attendance ADD COLUMN IF NOT EXISTS night_minutes INTEGER NOT NULL DEFAULT 0 CHECK (night_minutes >= 0);

-- 4. Saved payroll details.
ALTER TABLE payroll_details ADD COLUMN IF NOT EXISTS basic_earned NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (basic_earned >= 0);
ALTER TABLE payroll_details ADD COLUMN IF NOT EXISTS manual_edits TEXT;

-- 5. Built-in pay items used by saved payrolls.
INSERT INTO payroll_item_types (item_code, item_name, category) VALUES
    ('ALLOWANCE', 'Allowance', 'EARNING'),
    ('HOLIDAY_PAY', 'Holiday Pay', 'EARNING'),
    ('REST_DAY_PAY', 'Rest Day Pay', 'EARNING'),
    ('NIGHT_DIFF', 'Night Differential', 'EARNING'),
    ('BONUS', 'Bonus / Adjustment', 'EARNING'),
    ('ADVANCE_PAY', 'Advance Pay', 'EARNING'),
    ('ATTENDANCE_DED', 'Absence / Late / Undertime', 'DEDUCTION')
ON CONFLICT (item_code) DO NOTHING;

COMMIT;
