-- =====================================================================
-- MCT Payroll System - Migration: v9 -> v10 (Daily pay and shifts)
--   * each company has its own shifts, and each employee is assigned to one
--   * every employee is paid by daily rate
--   * each attendance day keeps the working minutes of the shift used for it
-- Idempotent single-transaction migration for existing v9 databases.
--
-- BEFORE RUNNING: run v9_to_v10_review.sql and check its lists with the owner, back up the database,
-- and close the app on every computer. A number saved as MONTHLY is kept as it is and becomes a daily rate.
-- =====================================================================

BEGIN;

-- A setting as the app reads it: the company's own value first, then the shared one, then the app's default.
CREATE OR REPLACE FUNCTION pg_temp.v10_setting(for_company BIGINT, setting TEXT, on_date DATE, fallback NUMERIC) RETURNS NUMERIC AS $$
    SELECT COALESCE((
        SELECT CASE WHEN btrim(s.setting_value) ~ '^[0-9]+(\.[0-9]+)?$' THEN btrim(s.setting_value)::numeric END
        FROM payroll_settings s
        WHERE s.setting_key = setting
          AND (s.company_id = for_company OR s.company_id IS NULL)
          AND s.effective_from <= on_date
          AND (s.effective_to IS NULL OR s.effective_to >= on_date)
        ORDER BY (s.company_id IS NOT NULL) DESC, s.effective_from DESC
        LIMIT 1), fallback)
$$ LANGUAGE sql STABLE;

-- The company whose shift and audit entries an employee gets. Older databases keep one company on the employee. Newer ones keep
-- a list of companies, and the first one is used. Reading the row as JSON works whether or not the old column is still there.
CREATE OR REPLACE FUNCTION pg_temp.v10_company(e employees) RETURNS BIGINT AS $$
    SELECT CASE WHEN to_jsonb(e) ? 'company_id' THEN (to_jsonb(e) ->> 'company_id')::bigint
                ELSE (SELECT min(ec.company_id) FROM employee_companies ec WHERE ec.employee_id = e.employee_id) END
$$ LANGUAGE sql STABLE;

-- 1. Shifts.
CREATE TABLE IF NOT EXISTS shifts (
    shift_id            BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    company_id          BIGINT      NOT NULL REFERENCES companies(company_id) ON DELETE CASCADE,
    shift_name          VARCHAR(50) NOT NULL,
    start_minute        INTEGER     NOT NULL,   -- minutes after midnight
    end_minute          INTEGER     NOT NULL,   -- not later than the start = the next morning
    break_start_minute  INTEGER     NOT NULL,
    break_minutes       INTEGER     NOT NULL,   -- 0 = no unpaid break
    is_default          BOOLEAN     NOT NULL DEFAULT FALSE,
    created_at          TIMESTAMPTZ NOT NULL DEFAULT now(),
    updated_at          TIMESTAMPTZ NOT NULL DEFAULT now(),
    CONSTRAINT ak_shifts_company_shift UNIQUE (company_id, shift_id),
    CONSTRAINT ck_shifts_times CHECK (start_minute BETWEEN 0 AND 1439 AND end_minute BETWEEN 0 AND 1439
        AND break_start_minute BETWEEN 0 AND 1439 AND start_minute <> end_minute),
    CONSTRAINT ck_shifts_break CHECK (break_minutes BETWEEN 0 AND 180)
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_shifts_company_name ON shifts (company_id, lower(shift_name));
CREATE UNIQUE INDEX IF NOT EXISTS ux_shifts_company_default ON shifts (company_id) WHERE is_default;

-- Supabase exposes public tables through its API; with RLS on and no policies only the app's owner role has access.
ALTER TABLE shifts ENABLE ROW LEVEL SECURITY;

DROP TRIGGER IF EXISTS trg_shifts_updated_at ON shifts;
CREATE TRIGGER trg_shifts_updated_at BEFORE UPDATE ON shifts
    FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 2. "Shift 1" for each company, made from the shift times in effect today.
DO $$
DECLARE
    today        DATE := (now() AT TIME ZONE 'Asia/Manila')::date;
    c            RECORD;
    shift_start  INTEGER;
    shift_end    INTEGER;
    rest_start   INTEGER;
    rest_length  INTEGER;
    full_length  INTEGER;
    rest_offset  INTEGER;
BEGIN
    FOR c IN SELECT company_id, company_name FROM companies co
             WHERE NOT EXISTS (SELECT 1 FROM shifts s WHERE s.company_id = co.company_id)
             ORDER BY company_id
    LOOP
        shift_start := pg_temp.v10_setting(c.company_id, 'shift_start', today, 480);
        shift_end   := pg_temp.v10_setting(c.company_id, 'shift_end', today, 1020);
        rest_start  := pg_temp.v10_setting(c.company_id, 'break_start', today, 720);
        rest_length := pg_temp.v10_setting(c.company_id, 'break_minutes', today, 60);
        IF shift_start = shift_end THEN
            RAISE EXCEPTION 'Company "%" (id %) has a shift that starts and ends at the same time. Correct its shift times in Payroll Configuration, then run this again.',
                c.company_name, c.company_id;
        END IF;

        full_length := (shift_end - shift_start + 1440) % 1440;
        rest_offset := (rest_start - shift_start + 1440) % 1440;
        IF rest_length > 0 AND (rest_offset = 0 OR rest_offset + rest_length >= full_length) THEN
            RAISE NOTICE 'Company "%" (id %): the break is outside the shift, so Shift 1 has no unpaid break.', c.company_name, c.company_id;
            rest_length := 0;
        END IF;
        IF full_length > 1080 OR full_length - rest_length < 60 THEN
            RAISE EXCEPTION 'Company "%" (id %) has a shift longer than 18 hours or with less than 1 working hour. Correct its shift times in Payroll Configuration, then run this again.',
                c.company_name, c.company_id;
        END IF;

        INSERT INTO shifts (company_id, shift_name, start_minute, end_minute, break_start_minute, break_minutes, is_default, created_at, updated_at)
        VALUES (c.company_id, 'Shift 1', shift_start, shift_end, rest_start, rest_length, TRUE, now(), now());
    END LOOP;
END $$;

-- 3. One shift per employee, always from the employee's own company.
ALTER TABLE employees ADD COLUMN IF NOT EXISTS shift_id BIGINT;
UPDATE employees e
SET shift_id = s.shift_id
FROM shifts s
WHERE s.company_id = pg_temp.v10_company(e) AND s.is_default AND e.role = 'EMPLOYEE' AND e.shift_id IS NULL;

DO $$
DECLARE
    has_company BOOLEAN := EXISTS (SELECT 1 FROM information_schema.columns
                                   WHERE table_schema = current_schema() AND table_name = 'employees' AND column_name = 'company_id');
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_employees_shift' AND conrelid = 'employees'::regclass) THEN
        IF has_company THEN
            ALTER TABLE employees ADD CONSTRAINT fk_employees_shift
                FOREIGN KEY (company_id, shift_id) REFERENCES shifts (company_id, shift_id);
        ELSE
            ALTER TABLE employees ADD CONSTRAINT fk_employees_shift
                FOREIGN KEY (shift_id) REFERENCES shifts (shift_id) ON DELETE SET NULL;
        END IF;
    END IF;
    IF has_company THEN
        CREATE INDEX IF NOT EXISTS ix_employees_company_shift ON employees (company_id, shift_id);
    ELSE
        CREATE INDEX IF NOT EXISTS ix_employees_shift ON employees (shift_id);
    END IF;
END $$;

-- 4. Working minutes of each recorded day. Days already recorded keep the hours per day their cutoff was using
--    (the value in effect on the cutoff's first day), so their hourly rate does not change.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                   WHERE table_schema = current_schema() AND table_name = 'attendance' AND column_name = 'scheduled_minutes') THEN
        ALTER TABLE attendance ADD COLUMN scheduled_minutes INTEGER NOT NULL DEFAULT 480
            CONSTRAINT ck_attendance_scheduled_minutes CHECK (scheduled_minutes BETWEEN 60 AND 1440);

        UPDATE attendance a
        SET scheduled_minutes = LEAST(1440, GREATEST(60, round(pg_temp.v10_setting(a.company_id, 'hours_per_day', d.cutoff_start, 8) * 60)))::integer
        FROM (
            SELECT m.company_id, m.attendance_date,
                   CASE WHEN extract(day FROM m.attendance_date) <= m.first_end THEN m.month_start ELSE m.month_start + m.first_end END AS cutoff_start
            FROM (
                SELECT x.company_id, x.attendance_date, x.month_start,
                       pg_temp.v10_setting(x.company_id, 'first_cutoff_end_day', x.month_start, 15)::integer AS first_end
                FROM (SELECT DISTINCT company_id, attendance_date, date_trunc('month', attendance_date)::date AS month_start FROM attendance) x
            ) m
        ) d
        WHERE d.company_id = a.company_id AND d.attendance_date = a.attendance_date;
    END IF;
END $$;

-- 5. Allowances and deductions for monthly or daily staff go to the people who get them now.
--    Must run before step 6, which removes the salary types this needs. No salary record counts as monthly, as in the app.
INSERT INTO payroll_item_rule_employees (rule_id, employee_id)
SELECT r.rule_id, e.employee_id
FROM payroll_item_rules r
JOIN employees e ON e.role = 'EMPLOYEE' AND (pg_temp.v10_company(e) = r.company_id
    OR (NOT to_jsonb(e) ? 'company_id' AND EXISTS (
        SELECT 1 FROM employee_companies ec WHERE ec.employee_id = e.employee_id AND ec.company_id = r.company_id)))
LEFT JOIN employee_salaries s ON s.employee_id = e.employee_id
WHERE r.eligibility IN ('MONTHLY','DAILY') AND COALESCE(s.salary_type, 'MONTHLY') = r.eligibility
ON CONFLICT DO NOTHING;
UPDATE payroll_item_rules SET eligibility = 'SELECTED' WHERE eligibility IN ('MONTHLY','DAILY');

-- 6. Everyone is paid by daily rate. The saved number stays the same.
INSERT INTO audit_logs (employee_id, company_id, module, action, table_name, record_id, old_values, new_values, created_at)
SELECT NULL, pg_temp.v10_company(e), 'EMPLOYEE', 'UPDATE', 'employee_salaries', e.employee_id,
       jsonb_build_object('salary_type', s.salary_type, 'basic_salary', s.basic_salary),
       jsonb_build_object('salary_type', 'DAILY', 'basic_salary', s.basic_salary, 'reason', 'Database update v10: all pay is daily'),
       now()
FROM employee_salaries s
JOIN employees e ON e.employee_id = s.employee_id
WHERE s.salary_type = 'MONTHLY';
UPDATE employee_salaries SET salary_type = 'DAILY' WHERE salary_type = 'MONTHLY';

-- 7. Only the new values are accepted from now on.
DO $$
DECLARE old RECORD;
BEGIN
    FOR old IN
        SELECT conrelid::regclass AS on_table, conname FROM pg_constraint
        WHERE contype = 'c' AND conname NOT LIKE 'ck\_%'
          AND ((conrelid = 'employee_salaries'::regclass AND pg_get_constraintdef(oid) LIKE '%salary_type%')
            OR (conrelid = 'payroll_item_rules'::regclass AND pg_get_constraintdef(oid) LIKE '%eligibility%'))
    LOOP
        EXECUTE format('ALTER TABLE %s DROP CONSTRAINT %I', old.on_table, old.conname);
    END LOOP;
END $$;
ALTER TABLE employee_salaries DROP CONSTRAINT IF EXISTS ck_employee_salaries_salary_type;
ALTER TABLE employee_salaries ADD CONSTRAINT ck_employee_salaries_salary_type CHECK (salary_type = 'DAILY');
ALTER TABLE employee_salaries ALTER COLUMN salary_type SET DEFAULT 'DAILY';
ALTER TABLE payroll_item_rules DROP CONSTRAINT IF EXISTS ck_payroll_item_rules_eligibility;
ALTER TABLE payroll_item_rules ADD CONSTRAINT ck_payroll_item_rules_eligibility CHECK (eligibility IN ('ALL','SELECTED'));

COMMIT;
