-- =====================================================================
-- MCT Payroll System - Lists to check with the owner before v9_to_v10_daily_pay_and_shifts.sql
-- Read only. Changes nothing, and refuses to if something here ever tried.
-- =====================================================================

BEGIN READ ONLY;

-- 1. Everyone saved as monthly. The number stays the same and becomes a DAILY rate.
--    Correct any number that is really a monthly salary first, or it will be paid per day.
SELECT c.company_name, e.employee_code, e.employee_name, e.status, s.basic_salary AS will_be_paid_per_day
FROM employee_salaries s
JOIN employees e ON e.employee_id = s.employee_id
-- Older databases keep one company on the employee, newer ones a list.
LEFT JOIN companies c ON c.company_id = CASE WHEN to_jsonb(e) ? 'company_id' THEN (to_jsonb(e) ->> 'company_id')::bigint
    ELSE (SELECT min(ec.company_id) FROM employee_companies ec WHERE ec.employee_id = e.employee_id) END
WHERE s.salary_type = 'MONTHLY'
ORDER BY s.basic_salary DESC, c.company_name, e.employee_name;

-- 2. Shift 1 of each company, and its working hours beside the hours per day used now.
--    Where they differ, the hourly rate changes for days recorded after the update.
WITH today AS (SELECT (now() AT TIME ZONE 'Asia/Manila')::date AS d),
defaults(setting_key, fallback) AS (VALUES
    ('shift_start', 480::numeric), ('shift_end', 1020), ('break_start', 720), ('break_minutes', 60), ('hours_per_day', 8)),
current_values AS (
    SELECT c.company_id, c.company_name, k.setting_key, COALESCE((
        SELECT CASE WHEN btrim(s.setting_value) ~ '^[0-9]+(\.[0-9]+)?$' THEN btrim(s.setting_value)::numeric END
        FROM payroll_settings s, today
        WHERE s.setting_key = k.setting_key
          AND (s.company_id = c.company_id OR s.company_id IS NULL)
          AND s.effective_from <= today.d AND (s.effective_to IS NULL OR s.effective_to >= today.d)
        ORDER BY (s.company_id IS NOT NULL) DESC, s.effective_from DESC
        LIMIT 1), k.fallback) AS value
    FROM companies c CROSS JOIN defaults k),
company_shift AS (
    SELECT company_id, company_name,
           max(value) FILTER (WHERE setting_key = 'shift_start')::int   AS start_minute,
           max(value) FILTER (WHERE setting_key = 'shift_end')::int     AS end_minute,
           max(value) FILTER (WHERE setting_key = 'break_start')::int   AS break_start,
           max(value) FILTER (WHERE setting_key = 'break_minutes')::int AS break_minutes,
           max(value) FILTER (WHERE setting_key = 'hours_per_day')      AS hours_per_day
    FROM current_values GROUP BY company_id, company_name),
checked AS (
    SELECT *, (end_minute - start_minute + 1440) % 1440 AS full_length,
           break_minutes = 0 OR ((break_start - start_minute + 1440) % 1440 > 0
               AND (break_start - start_minute + 1440) % 1440 + break_minutes < (end_minute - start_minute + 1440) % 1440) AS break_fits
    FROM company_shift)
SELECT company_name,
       to_char(TIME '00:00' + start_minute * INTERVAL '1 minute', 'HH12:MI AM') AS shift_start,
       to_char(TIME '00:00' + end_minute * INTERVAL '1 minute', 'HH12:MI AM')   AS shift_end,
       CASE WHEN break_fits THEN break_minutes ELSE 0 END                       AS break_minutes,
       round((full_length - CASE WHEN break_fits THEN break_minutes ELSE 0 END) / 60.0, 2) AS shift_working_hours,
       hours_per_day AS hours_per_day_now,
       concat_ws('; ',
           CASE WHEN full_length = 0 THEN 'STOPS THE UPDATE: starts and ends at the same time' END,
           CASE WHEN full_length > 1080 OR (full_length > 0 AND full_length - CASE WHEN break_fits THEN break_minutes ELSE 0 END < 60)
                THEN 'STOPS THE UPDATE: longer than 18 hours or under 1 working hour' END,
           CASE WHEN NOT break_fits THEN 'break is outside the shift, so it becomes 0' END,
           CASE WHEN full_length - CASE WHEN break_fits THEN break_minutes ELSE 0 END <> hours_per_day * 60
                THEN 'hourly rate changes for new days' END) AS check_this
FROM checked ORDER BY company_name;

-- 3. Shift time changes dated in the future. They are not carried over and must be entered again.
SELECT COALESCE(c.company_name, 'All companies') AS company_name, s.setting_key, s.setting_value AS minutes, s.effective_from
FROM payroll_settings s
LEFT JOIN companies c ON c.company_id = s.company_id
WHERE s.setting_key IN ('shift_start','shift_end','break_start','break_minutes')
  AND s.effective_from > (now() AT TIME ZONE 'Asia/Manila')::date
ORDER BY 1, s.effective_from;

-- 4. Allowances and deductions for monthly or daily staff, and who will stay on each list.
SELECT c.company_name, t.item_name, r.eligibility AS now_for, r.effective_from,
       string_agg(e.employee_name, ', ' ORDER BY e.employee_name) AS will_be_selected
FROM payroll_item_rules r
JOIN companies c ON c.company_id = r.company_id
JOIN payroll_item_types t ON t.item_type_id = r.item_type_id
LEFT JOIN (employees e LEFT JOIN employee_salaries s ON s.employee_id = e.employee_id)
       ON e.role = 'EMPLOYEE' AND (CASE WHEN to_jsonb(e) ? 'company_id' THEN (to_jsonb(e) ->> 'company_id')::bigint = r.company_id
           ELSE EXISTS (SELECT 1 FROM employee_companies ec WHERE ec.employee_id = e.employee_id AND ec.company_id = r.company_id) END) AND COALESCE(s.salary_type, 'MONTHLY') = r.eligibility
WHERE r.eligibility IN ('MONTHLY','DAILY')
GROUP BY c.company_name, t.item_name, r.eligibility, r.effective_from, r.rule_id
ORDER BY 1, 2, r.effective_from;

ROLLBACK;
